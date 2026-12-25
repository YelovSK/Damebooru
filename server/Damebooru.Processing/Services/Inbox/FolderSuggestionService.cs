using System.Text.RegularExpressions;
using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Data;
using Damebooru.Processing.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services;

/// <summary>
/// Ranks library folders as destinations for a post by name: a folder named after one of the post's
/// character, copyright or artist tags, or an alias of one, is a match, scored by how sure the tag is.
/// Folder tags never count: they are the answer, not evidence.
/// </summary>
public partial class FolderSuggestionService
{
    private const double NameMatchConfidence = 0.99;
    // A subfolder this confident replaces its ancestors, so "Series/Character" wins over "Series".
    private const double ConfidentDescendantScore = 0.5;
    private const int MaxSuggestions = 5;
    private const int MaxReasons = 3;

    private static readonly TagCategoryKind[] NamedCategories = [TagCategoryKind.Character, TagCategoryKind.Copyright, TagCategoryKind.Artist];

    private readonly DamebooruDbContext _context;

    public FolderSuggestionService(DamebooruDbContext context)
    {
        _context = context;
    }

    public async Task<List<PostFolderSuggestionsDto>> SuggestAsync(IReadOnlyCollection<int> postIds, CancellationToken cancellationToken)
    {
        var ids = postIds.Distinct().ToList();
        var locations = await LoadLocationsAsync(ids, cancellationToken);
        var unsorted = ids.Where(id => !locations.ContainsKey(id)).ToList();
        var tags = await LoadTagsAsync(unsorted, cancellationToken);
        var needsPrediction = (await _context.Posts
                .AsNoTracking()
                .Where(p => unsorted.Contains(p.Id) && p.AiPredictionDate == null && EF.Functions.Like(p.ContentType, "image/%"))
                .Select(p => p.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var folders = tags.Count == 0 ? [] : await LoadFoldersAsync(cancellationToken);
        var index = await IndexByNameAsync(folders.SelectMany(f => f.SelfAndAncestors()).Distinct(), cancellationToken);

        return ids
            .Select(postId =>
            {
                var existing = locations.GetValueOrDefault(postId) ?? [];
                return new PostFolderSuggestionsDto
                {
                    PostId = postId,
                    ExistingLocations = existing.Select(f => new FolderLocationDto { LibraryId = f.LibraryId, Folder = f.Path }).ToList(),
                    NeedsPrediction = needsPrediction.Contains(postId),
                    Suggestions = tags.TryGetValue(postId, out var named) ? Rank(index, named.Values) : [],
                };
            })
            .ToList();
    }

    /// <summary>
    /// Asks for suggestions for random sorted posts as if each were not sorted yet, and counts how often the real folder comes up.
    /// </summary>
    public async Task<FolderSuggestionEvaluationDto> EvaluateAsync(int sampleSize, CancellationToken cancellationToken)
    {
        var sortedPosts = await _context.Posts
            .AsNoTracking()
            .WhereSortedAsync(_context, cancellationToken);
        var postIds = await sortedPosts
            .Where(p => p.PostTags.Any(pt => pt.Source != PostTagSource.Folder && NamedCategories.Contains(pt.Tag.Category)))
            .OrderBy(_ => EF.Functions.Random())
            .Select(p => p.Id)
            .Take(sampleSize)
            .ToListAsync(cancellationToken);

        var locations = await LoadLocationsAsync(null, cancellationToken);
        var tags = await LoadTagsAsync(postIds, cancellationToken);
        var postsPerSubtree = locations.Values
            .SelectMany(paths => paths.SelectMany(f => f.SelfAndAncestors()).Distinct())
            .CountBy(f => f)
            .ToDictionary();
        var index = await IndexByNameAsync(postsPerSubtree.Keys, cancellationToken);
        var evaluation = new FolderSuggestionEvaluationDto { Sampled = postIds.Count };
        foreach (var postId in postIds)
        {
            var actual = locations.GetValueOrDefault(postId) ?? [];
            var onlyHere = actual.SelectMany(f => f.SelfAndAncestors()).Where(f => postsPerSubtree[f] == 1).ToHashSet();
            var suggested = tags.TryGetValue(postId, out var named) ? Rank(index, named.Values, onlyHere) : [];
            var rank = suggested.FindIndex(s => actual.Contains(new FolderKey(s.LibraryId, s.Folder)));

            if (suggested.Count == 0)
            {
                evaluation.WithoutSuggestions++;
            }

            if (rank == 0)
            {
                evaluation.Top1Hits++;
            }

            if (rank is >= 0 and < 3)
            {
                evaluation.Top3Hits++;
            }
            else
            {
                evaluation.Misses.Add(new FolderSuggestionMissDto
                {
                    PostId = postId,
                    Actual = actual.Select(f => new FolderLocationDto { LibraryId = f.LibraryId, Folder = f.Path }).ToList(),
                    Suggested = suggested,
                });
            }
        }

        return evaluation;
    }

    private async Task<Dictionary<int, HashSet<FolderKey>>> LoadLocationsAsync(
        IReadOnlyCollection<int>? postIds, CancellationToken cancellationToken)
    {
        var query = _context.PostFiles.AsNoTracking().Where(pf => pf.Library.Kind != LibraryKind.Inbox);
        if (postIds != null)
        {
            query = query.Where(pf => postIds.Contains(pf.PostId));
        }

        var files = await query.Select(pf => new { pf.PostId, pf.LibraryId, pf.RelativePath }).ToListAsync(cancellationToken);
        return files.GroupBy(f => f.PostId)
            .ToDictionary(g => g.Key, g => g.Select(f => new FolderKey(f.LibraryId, DirectoryOf(f.RelativePath))).ToHashSet());
    }

    private Task<HashSet<FolderKey>> LoadFoldersAsync(CancellationToken cancellationToken)
        => _context.PostFiles
            .AsNoTracking()
            .Where(pf => pf.Library.Kind != LibraryKind.Inbox)
            .Select(pf => new FolderKey(pf.LibraryId, DirectoryOf(pf.RelativePath)))
            .ToHashSetAsync(cancellationToken);

    private async Task<Dictionary<int, Dictionary<string, NamedTag>>> LoadTagsAsync(
        IReadOnlyCollection<int> postIds, CancellationToken cancellationToken)
    {
        var postTags = await _context.PostTags
            .AsNoTracking()
            .Where(pt => postIds.Contains(pt.PostId) && pt.Source != PostTagSource.Folder && NamedCategories.Contains(pt.Tag.Category))
            .Select(pt => new { pt.PostId, pt.Tag.Name, pt.Tag.Category, pt.Source })
            .ToListAsync(cancellationToken);
        var predictions = await _context.PostAiPredictions
            .AsNoTracking()
            .Where(p => postIds.Contains(p.PostId) && NamedCategories.Contains(p.Category))
            .Select(p => new { p.PostId, p.TagName, p.Category, p.Score })
            .ToListAsync(cancellationToken);

        // Predictions keep the name they were saved with, which may have become an alias since.
        var canonicalNames = await TagResolver.CanonicalNamesAsync(_context, predictions.Select(p => p.TagName), cancellationToken);
        var predictionScores = predictions
            .GroupBy(p => (p.PostId, TagName: canonicalNames[p.TagName]))
            .ToDictionary(g => g.Key, g => (double)g.Max(p => p.Score));

        var tagsByPost = new Dictionary<int, Dictionary<string, NamedTag>>();
        void Add(int postId, string name, TagCategoryKind category, double confidence)
        {
            var tags = tagsByPost.TryGetValue(postId, out var existing) ? existing : tagsByPost[postId] = [];
            if (!tags.TryGetValue(name, out var current) || current.Confidence < confidence)
            {
                tags[name] = new NamedTag(name, category, confidence);
            }
        }

        foreach (var tag in postTags)
        {
            // Applied AI tags keep their prediction score when there is one; other sources are taken as certain.
            var confidence = tag.Source == PostTagSource.Ai && predictionScores.TryGetValue((tag.PostId, tag.Name), out var score) ? score : 1.0;
            Add(tag.PostId, tag.Name, tag.Category, confidence);
        }

        foreach (var prediction in predictions)
        {
            Add(prediction.PostId, canonicalNames[prediction.TagName], prediction.Category, (double)prediction.Score);
        }

        return tagsByPost;
    }

    private static string DirectoryOf(string relativePath)
    {
        var separator = relativePath.LastIndexOf('/');
        return separator < 0 ? string.Empty : relativePath[..separator];
    }

    /// <summary>
    /// Compares tag names with folder names. Folders can't contain characters like ':' on Windows,
    /// so "rem (re zero)" stands for the tag "rem_(re:zero)"; blanking those characters matches both.
    /// </summary>
    private static string NameKey(string name)
        => Tag.NormalizeName(FolderNameSeparatorRegex().Replace(name, "_")).TrimEnd('.', '_');

    [GeneratedRegex(@"[\s<>:""/\\|?*]+")]
    private static partial Regex FolderNameSeparatorRegex();

    private readonly record struct FolderKey(int LibraryId, string Path)
    {
        public bool IsAncestorOf(FolderKey other)
            => LibraryId == other.LibraryId
                && other.Path.Length > Path.Length
                && (Path.Length == 0 || other.Path.StartsWith(Path + "/", StringComparison.Ordinal));

        public IEnumerable<FolderKey> SelfAndAncestors()
        {
            for (var path = Path; ; path = DirectoryOf(path))
            {
                yield return this with { Path = path };
                if (path.Length == 0)
                {
                    yield break;
                }
            }
        }
    }

    private sealed record NamedTag(string Name, TagCategoryKind Category, double Confidence);

    private sealed record Match(double Score, string Reason);

    private async Task<ILookup<string, FolderKey>> IndexByNameAsync(IEnumerable<FolderKey> folders, CancellationToken cancellationToken)
    {
        var aliases = await _context.TagAliases
            .AsNoTracking()
            .Select(alias => new { alias.Name, TargetName = alias.TargetTag.Name })
            .ToListAsync(cancellationToken);
        var targetsByAlias = aliases.ToLookup(alias => NameKey(alias.Name), alias => NameKey(alias.TargetName));

        return folders
            .Where(f => f.Path.Length > 0)
            .SelectMany(f =>
            {
                var name = NameKey(f.Path[(f.Path.LastIndexOf('/') + 1)..]);
                return targetsByAlias[name].Append(name).Distinct().Select(key => (Key: key, Folder: f));
            })
            .ToLookup(x => x.Key, x => x.Folder);
    }

    private static List<FolderSuggestionDto> Rank(
        ILookup<string, FolderKey> index, IEnumerable<NamedTag> tags, HashSet<FolderKey>? excluded = null)
    {
        var matches = new Dictionary<FolderKey, List<Match>>();
        foreach (var tag in tags)
        {
            var name = NameKey(tag.Name);
            if (name.Length == 0)
            {
                continue;
            }

            foreach (var folder in index[name])
            {
                if (excluded?.Contains(folder) == true)
                {
                    continue;
                }

                (matches.TryGetValue(folder, out var list) ? list : matches[folder] = []).Add(new Match(
                    NameMatchConfidence * tag.Confidence,
                    $"{tag.Category} tag \"{tag.Name}\" ({tag.Confidence:P0})"));
            }
        }

        var scored = matches
            .Select(m => (Folder: m.Key, Score: m.Value.Max(x => x.Score), Matches: m.Value))
            .ToList();

        return scored
            .Where(s => !scored.Any(other => s.Folder.IsAncestorOf(other.Folder) && other.Score >= ConfidentDescendantScore))
            .OrderByDescending(s => s.Score)
            .Take(MaxSuggestions)
            .Select(s => new FolderSuggestionDto
            {
                LibraryId = s.Folder.LibraryId,
                Folder = s.Folder.Path,
                Score = s.Score,
                Reasons = s.Matches.OrderByDescending(m => m.Score).Take(MaxReasons).Select(m => m.Reason).ToList(),
            })
            .ToList();
    }
}
