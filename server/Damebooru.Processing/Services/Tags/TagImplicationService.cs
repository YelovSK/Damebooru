using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services;

public class TagImplicationService
{
    private const int SuggestionLimit = 500;
    private const int ListLimit = 500;

    private readonly DamebooruDbContext _context;

    public TagImplicationService(DamebooruDbContext context)
    {
        _context = context;
    }

    public async Task<Result<TagImplicationsDto>> GetAsync(int tagId, CancellationToken cancellationToken = default)
    {
        if (!await _context.Tags.AnyAsync(t => t.Id == tagId, cancellationToken))
        {
            return Error.NotFound("Tag not found.");
        }

        return new TagImplicationsDto
        {
            Implies = await _context.TagImplications
                .AsNoTracking()
                .Where(i => i.TagId == tagId)
                .Select(i => i.ImpliedTag)
                .OrderBy(t => t.Name)
                .Select(t => new TagDto { Id = t.Id, Name = t.Name, Category = t.Category, Usages = t.PostCount })
                .ToListAsync(cancellationToken),
            ImpliedBy = await _context.TagImplications
                .AsNoTracking()
                .Where(i => i.ImpliedTagId == tagId)
                .Select(i => i.Tag)
                .OrderBy(t => t.Name)
                .Select(t => new TagDto { Id = t.Id, Name = t.Name, Category = t.Category, Usages = t.PostCount })
                .ToListAsync(cancellationToken),
        };
    }

    public async Task<Result> AddAsync(int tagId, int impliedTagId)
    {
        if (tagId == impliedTagId)
        {
            return Error.InvalidInput("A tag can't imply itself.");
        }

        var names = await _context.Tags
            .Where(t => t.Id == tagId || t.Id == impliedTagId)
            .ToDictionaryAsync(t => t.Id, t => t.Name);
        if (names.Count < 2)
        {
            return Error.NotFound("Tag not found.");
        }

        if (await _context.TagImplications.AnyAsync(i => i.TagId == tagId && i.ImpliedTagId == impliedTagId))
        {
            return new Ok();
        }

        var graph = await LoadGraphAsync();
        if (Reachable(graph, impliedTagId).Contains(tagId))
        {
            return Error.Conflict($"\"{names[impliedTagId]}\" already implies \"{names[tagId]}\".");
        }

        _context.TagImplications.Add(new TagImplication { TagId = tagId, ImpliedTagId = impliedTagId });
        await _context.TagImplicationDismissals
            .Where(d => d.TagId == tagId && d.ImpliedTagId == impliedTagId)
            .ExecuteDeleteAsync();
        await _context.SaveChangesAsync();
        return new Ok();
    }

    /// <summary>Implications where either tag's name contains the query, grouped by the implied tag.</summary>
    public async Task<TagImplicationListDto> ListAsync(string? query, CancellationToken cancellationToken = default)
    {
        var implications = _context.TagImplications.AsNoTracking();
        var search = Tag.NormalizeName(query);
        if (search.Length > 0)
        {
            implications = implications.Where(i => i.Tag.Name.Contains(search) || i.ImpliedTag.Name.Contains(search));
        }

        return new TagImplicationListDto
        {
            TotalCount = await implications.CountAsync(cancellationToken),
            Items = await implications
                .OrderBy(i => i.ImpliedTag.Name)
                .ThenBy(i => i.Tag.Name)
                .Take(ListLimit)
                .Select(i => new TagImplicationDto
                {
                    Tag = new TagDto { Id = i.Tag.Id, Name = i.Tag.Name, Category = i.Tag.Category, Usages = i.Tag.PostCount },
                    ImpliedTag = new TagDto { Id = i.ImpliedTag.Id, Name = i.ImpliedTag.Name, Category = i.ImpliedTag.Category, Usages = i.ImpliedTag.PostCount },
                })
                .ToListAsync(cancellationToken),
        };
    }

    public async Task RemoveManyAsync(IReadOnlyCollection<TagImplicationPairDto> pairs)
    {
        var requested = pairs.Select(p => (p.TagId, p.ImpliedTagId)).ToHashSet();
        var tagIds = requested.Select(p => p.TagId).Distinct().ToList();
        var implications = await _context.TagImplications.Where(i => tagIds.Contains(i.TagId)).ToListAsync();
        _context.TagImplications.RemoveRange(implications.Where(i => requested.Contains((i.TagId, i.ImpliedTagId))));
        await _context.SaveChangesAsync();
    }

    public async Task<Result> RemoveAsync(int tagId, int impliedTagId)
    {
        var implication = await _context.TagImplications.FirstOrDefaultAsync(i => i.TagId == tagId && i.ImpliedTagId == impliedTagId);
        if (implication == null)
        {
            return Error.NotFound("Implication not found.");
        }

        _context.TagImplications.Remove(implication);
        await _context.SaveChangesAsync();
        return new Ok();
    }

    /// <summary>Adds the implications that don't already hold and don't close a loop.</summary>
    public async Task<TagImplicationBulkResultDto> AddManyAsync(IReadOnlyCollection<TagImplicationPairDto> pairs)
    {
        var requested = pairs.Select(p => (p.TagId, p.ImpliedTagId)).Distinct().ToList();
        var tagIds = requested.SelectMany(p => new[] { p.TagId, p.ImpliedTagId }).Distinct().ToList();
        var existingTagIds = (await _context.Tags.Where(t => tagIds.Contains(t.Id)).Select(t => t.Id).ToListAsync()).ToHashSet();
        var graph = await LoadGraphAsync();

        var added = new List<(int TagId, int ImpliedTagId)>();
        foreach (var (tagId, impliedTagId) in requested)
        {
            if (tagId == impliedTagId
                || !existingTagIds.Contains(tagId)
                || !existingTagIds.Contains(impliedTagId)
                || Reachable(graph, tagId).Contains(impliedTagId)
                || Reachable(graph, impliedTagId).Contains(tagId))
            {
                continue;
            }

            AddEdge(graph, tagId, impliedTagId);
            added.Add((tagId, impliedTagId));
            _context.TagImplications.Add(new TagImplication { TagId = tagId, ImpliedTagId = impliedTagId });
        }

        var addedTagIds = added.Select(p => p.TagId).Distinct().ToList();
        var dismissals = await _context.TagImplicationDismissals.Where(d => addedTagIds.Contains(d.TagId)).ToListAsync();
        _context.TagImplicationDismissals.RemoveRange(dismissals.Where(d => added.Contains((d.TagId, d.ImpliedTagId))));
        await _context.SaveChangesAsync();

        return new TagImplicationBulkResultDto { Added = added.Count, Skipped = requested.Count - added.Count };
    }

    public async Task DismissSuggestionsAsync(IReadOnlyCollection<TagImplicationPairDto> pairs)
    {
        var requested = pairs.Select(p => (p.TagId, p.ImpliedTagId)).Distinct().ToList();
        var tagIds = requested.SelectMany(p => new[] { p.TagId, p.ImpliedTagId }).Distinct().ToList();
        var existingTagIds = (await _context.Tags.Where(t => tagIds.Contains(t.Id)).Select(t => t.Id).ToListAsync()).ToHashSet();
        var antecedentIds = requested.Select(p => p.TagId).Distinct().ToList();
        var dismissed = (await _context.TagImplicationDismissals
                .Where(d => antecedentIds.Contains(d.TagId))
                .Select(d => new { d.TagId, d.ImpliedTagId })
                .ToListAsync())
            .Select(d => (d.TagId, d.ImpliedTagId))
            .ToHashSet();

        _context.TagImplicationDismissals.AddRange(requested
            .Where(p => existingTagIds.Contains(p.TagId) && existingTagIds.Contains(p.ImpliedTagId) && !dismissed.Contains(p))
            .Select(p => new TagImplicationDismissal { TagId = p.TagId, ImpliedTagId = p.ImpliedTagId }));
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Pairs where at least the given share of posts with one tag also have the other. When that holds both ways
    /// only the narrower tag is suggested to imply the broader one, since the reverse would close a loop.
    /// </summary>
    public async Task<TagImplicationSuggestionListDto> GetSuggestionsAsync(
        TagImplicationSuggestionFilter filter,
        CancellationToken cancellationToken = default)
    {
        var minSharePercent = Math.Clamp(filter.MinSharePercent, 50, 100);
        var minPosts = Math.Max(filter.MinPosts, 2);
        var tagCategories = filter.TagCategories is { Count: > 0 } fromCategories ? fromCategories.ToHashSet() : null;
        var impliedCategories = filter.ImpliedCategories is { Count: > 0 } toCategories ? toCategories.ToHashSet() : null;

        var tags = await _context.Tags.AsNoTracking().ToDictionaryAsync(t => t.Id, cancellationToken);
        // An implied tag is on at least the needed share of the smallest allowed antecedent's posts.
        var candidateTagIds = tags.Values
            .Where(t => (t.PostCount >= minPosts && CanImply(t.Id)) || (t.PostCount >= Needed(minPosts) && CanBeImplied(t.Id)))
            .Select(t => t.Id)
            .ToList();
        // Tuples are structs, so reading half a million rows doesn't allocate an object per row.
        List<(int PostId, int TagId)> links = await _context.PostTags
            .AsNoTracking()
            .Where(pt => candidateTagIds.Contains(pt.TagId))
            .Select(pt => new { pt.PostId, pt.TagId })
            .Distinct()
            .Select(link => ValueTuple.Create(link.PostId, link.TagId))
            .ToListAsync(cancellationToken);

        int Needed(int postCount) => (postCount * minSharePercent + 99) / 100;
        bool CanImply(int tagId) => tagCategories == null || tagCategories.Contains(tags[tagId].Category);
        bool CanBeImplied(int tagId) => impliedCategories == null || impliedCategories.Contains(tags[tagId].Category);

        // Counting touches every pair of tags on every post, so tags get dense indexes and the counts live in flat arrays.
        var tagIds = links.Select(link => link.TagId).Distinct().ToArray();
        var tagIndexes = tagIds.Select((tagId, index) => (tagId, index)).ToDictionary(entry => entry.tagId, entry => entry.index);
        var tagsByPost = links
            .GroupBy(link => link.PostId, link => tagIndexes[link.TagId])
            .Select(group => group.ToArray())
            .ToArray();
        var postsByTag = new List<int>[tagIds.Length];
        for (var tag = 0; tag < tagIds.Length; tag++)
        {
            postsByTag[tag] = [];
        }

        for (var post = 0; post < tagsByPost.Length; post++)
        {
            foreach (var tag in tagsByPost[post])
            {
                postsByTag[tag].Add(post);
            }
        }

        var canImply = tagIds.Select(CanImply).ToArray();
        var canBeImplied = tagIds.Select(CanBeImplied).ToArray();
        var candidates = new List<(int TagId, int ImpliedTagId, int PostCount, int ImpliedPostCount, int Shared)>();
        // Each tag's counts are independent, so threads split the tags, each with its own counter array.
        Parallel.For(
            0,
            tagIds.Length,
            new ParallelOptions { CancellationToken = cancellationToken },
            () => (Shared: new int[tagIds.Length], Seen: new List<int>(), Found: new List<(int, int, int, int, int)>()),
            (tag, _, state) =>
            {
                var postCount = postsByTag[tag].Count;
                if (postCount < minPosts || !canImply[tag])
                {
                    return state;
                }

                var needed = Needed(postCount);
                foreach (var post in postsByTag[tag])
                {
                    foreach (var other in tagsByPost[post])
                    {
                        if (other != tag && postsByTag[other].Count >= needed && canBeImplied[other] && state.Shared[other]++ == 0)
                        {
                            state.Seen.Add(other);
                        }
                    }
                }

                foreach (var other in state.Seen)
                {
                    if (state.Shared[other] >= needed)
                    {
                        state.Found.Add((tagIds[tag], tagIds[other], postCount, postsByTag[other].Count, state.Shared[other]));
                    }

                    state.Shared[other] = 0;
                }

                state.Seen.Clear();
                return state;
            },
            state =>
            {
                lock (candidates)
                {
                    candidates.AddRange(state.Found);
                }
            });

        var graph = await LoadGraphAsync(cancellationToken);
        var reachable = new Dictionary<int, HashSet<int>>();
        HashSet<int> ReachableFrom(int tagId)
            => reachable.TryGetValue(tagId, out var cached) ? cached : reachable[tagId] = Reachable(graph, tagId);
        var dismissed = (await _context.TagImplicationDismissals
                .AsNoTracking()
                .Select(d => new { d.TagId, d.ImpliedTagId })
                .ToListAsync(cancellationToken))
            .Select(d => (d.TagId, d.ImpliedTagId))
            .ToHashSet();

        var suggestions = candidates
            .Where(c =>
            {
                var reverseQualifies = c.ImpliedPostCount >= minPosts && c.Shared >= Needed(c.ImpliedPostCount)
                    && CanImply(c.ImpliedTagId) && CanBeImplied(c.TagId);
                return !reverseQualifies
                    || c.PostCount < c.ImpliedPostCount
                    || (c.PostCount == c.ImpliedPostCount && c.TagId < c.ImpliedTagId);
            })
            .Where(c => !dismissed.Contains((c.TagId, c.ImpliedTagId))
                && !ReachableFrom(c.TagId).Contains(c.ImpliedTagId)
                && !ReachableFrom(c.ImpliedTagId).Contains(c.TagId))
            .OrderByDescending(c => c.PostCount)
            .ThenByDescending(c => c.Shared)
            .ThenBy(c => tags[c.TagId].Name)
            .ThenBy(c => tags[c.ImpliedTagId].Name)
            .ToList();

        return new TagImplicationSuggestionListDto
        {
            TotalCount = suggestions.Count,
            Items = suggestions
                .Take(SuggestionLimit)
                .Select(c => new TagImplicationSuggestionDto
                {
                    Tag = ToDto(tags[c.TagId]),
                    ImpliedTag = ToDto(tags[c.ImpliedTagId]),
                    PostCount = c.PostCount,
                    SharedPostCount = c.Shared,
                })
                .ToList(),
        };
    }

    private async Task<Dictionary<int, List<int>>> LoadGraphAsync(CancellationToken cancellationToken = default)
    {
        var graph = new Dictionary<int, List<int>>();
        foreach (var implication in await _context.TagImplications.AsNoTracking().ToListAsync(cancellationToken))
        {
            AddEdge(graph, implication.TagId, implication.ImpliedTagId);
        }

        return graph;
    }

    private static void AddEdge(Dictionary<int, List<int>> graph, int tagId, int impliedTagId)
    {
        if (!graph.TryGetValue(tagId, out var implied))
        {
            graph[tagId] = implied = [];
        }

        implied.Add(impliedTagId);
    }

    private static HashSet<int> Reachable(Dictionary<int, List<int>> graph, int tagId)
    {
        var seen = new HashSet<int>();
        var pending = new Stack<int>(graph.GetValueOrDefault(tagId) ?? []);
        while (pending.TryPop(out var next))
        {
            if (seen.Add(next))
            {
                foreach (var implied in graph.GetValueOrDefault(next) ?? [])
                {
                    pending.Push(implied);
                }
            }
        }

        return seen;
    }

    private static TagDto ToDto(Tag tag)
        => new() { Id = tag.Id, Name = tag.Name, Category = tag.Category, Usages = tag.PostCount };
}
