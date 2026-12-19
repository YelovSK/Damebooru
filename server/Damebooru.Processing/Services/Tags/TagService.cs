using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services;

public class TagService
{
    private readonly DamebooruDbContext _context;

    public TagService(DamebooruDbContext context)
    {
        _context = context;
    }

    public async Task<TagListDto> GetTagsAsync(
        string? query = null,
        int page = 1,
        int pageSize = 100,
        string? sortBy = null,
        string? sortDirection = null,
        CancellationToken cancellationToken = default)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 100;
        if (pageSize > 500) pageSize = 500;

        var q = _context.Tags.AsQueryable();

        var search = NormalizeSearchTerm(query);
        if (!string.IsNullOrWhiteSpace(search))
        {
            q = q.Where(t => t.Name.Contains(search) || t.Aliases.Any(a => a.Name.Contains(search)));
        }

        var totalCount = await q.CountAsync(cancellationToken);
        var sorted = ApplySorting(q, sortBy, sortDirection);
        var items = await sorted
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new TagDto
            {
                Id = t.Id,
                Name = t.Name,
                Category = t.Category,
                Usages = t.PostCount,
                MatchedAlias = search.Length == 0 || t.Name.Contains(search)
                    ? null
                    : t.Aliases.Where(a => a.Name.Contains(search)).OrderBy(a => a.Name).Select(a => a.Name).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        return new TagListDto
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<Result<TagDto>> CreateTagAsync(CreateTagDto dto)
    {
        var name = Tag.NormalizeName(dto.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return Error.InvalidInput("Tag name cannot be empty.");
        }

        var exists = await _context.Tags.AnyAsync(t => t.Name == name);
        if (exists)
        {
            return Error.Conflict("Tag already exists.");
        }

        if (await FindAliasTargetNameAsync(name) is { } aliasTarget)
        {
            return Error.Conflict($"\"{name}\" is an alias of \"{aliasTarget}\".");
        }

        var tag = new Tag
        {
            Name = name,
            Category = dto.Category
        };

        _context.Tags.Add(tag);
        await _context.SaveChangesAsync();

        return new TagDto
        {
            Id = tag.Id,
            Name = tag.Name,
            Category = tag.Category,
            Usages = 0
        };
    }

    public async Task<Result<TagDto>> UpdateTagAsync(int id, UpdateTagDto dto)
    {
        var tag = await _context.Tags.FirstOrDefaultAsync(t => t.Id == id);
        if (tag == null)
        {
            return Error.NotFound("Tag not found.");
        }

        var name = Tag.NormalizeName(dto.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return Error.InvalidInput("Tag name cannot be empty.");
        }

        var duplicate = await _context.Tags.AnyAsync(t => t.Id != id && t.Name == name);
        if (duplicate)
        {
            return Error.Conflict("Another tag with this name already exists.");
        }

        if (name != tag.Name)
        {
            var alias = await _context.TagAliases.Include(a => a.TargetTag).FirstOrDefaultAsync(a => a.Name == name);
            if (alias != null && alias.TargetTagId != id)
            {
                return Error.Conflict($"\"{name}\" is an alias of \"{alias.TargetTag.Name}\".");
            }

            if (alias != null)
            {
                _context.TagAliases.Remove(alias);
            }

            // Sources that still use the old name keep landing on this tag.
            _context.TagAliases.Add(new TagAlias { Name = tag.Name, TargetTagId = id });
            tag.Name = name;
        }

        tag.Category = dto.Category;
        await _context.SaveChangesAsync();

        var updated = await _context.Tags
            .Where(t => t.Id == id)
            .Select(t => new TagDto
            {
                Id = t.Id,
                Name = t.Name,
                Category = t.Category,
                Usages = t.PostCount
            })
            .FirstAsync();

        return updated;
    }

    public async Task<Result> MergeTagAsync(int sourceTagId, int targetTagId)
    {
        if (sourceTagId == targetTagId)
        {
            return Error.InvalidInput("Cannot merge a tag into itself.");
        }

        var source = await _context.Tags.FirstOrDefaultAsync(t => t.Id == sourceTagId);
        if (source == null)
        {
            return Error.NotFound("Source tag not found.");
        }

        var target = await _context.Tags.FirstOrDefaultAsync(t => t.Id == targetTagId);
        if (target == null)
        {
            return Error.NotFound("Target tag not found.");
        }

        var targetAssignments = await _context.PostTags
            .Where(pt => pt.TagId == target.Id)
            .Select(pt => new { pt.PostId, pt.Source })
            .ToHashSetAsync();

        var sourceLinks = await _context.PostTags
            .Where(pt => pt.TagId == source.Id)
            .ToListAsync();

        foreach (var link in sourceLinks)
        {
            var targetKey = new { link.PostId, link.Source };
            if (!targetAssignments.Contains(targetKey))
            {
                _context.PostTags.Add(new PostTag
                {
                    PostId = link.PostId,
                    TagId = target.Id,
                    Source = link.Source
                });
            }
        }

        _context.PostTags.RemoveRange(sourceLinks);

        // Transfer category from source to target if target has none
        if (target.Category == TagCategoryKind.General && source.Category != TagCategoryKind.General)
        {
            target.Category = source.Category;
        }

        foreach (var alias in await _context.TagAliases.Where(a => a.TargetTagId == source.Id).ToListAsync())
        {
            alias.TargetTagId = target.Id;
        }

        await MoveImplicationsAsync(source.Id, target.Id);

        _context.TagAliases.Add(new TagAlias { Name = source.Name, TargetTagId = target.Id });

        _context.Tags.Remove(source);
        await _context.SaveChangesAsync();
        return new Ok();
    }

    private async Task MoveImplicationsAsync(int sourceTagId, int targetTagId)
    {
        var implications = await _context.TagImplications
            .Where(i => i.TagId == sourceTagId || i.ImpliedTagId == sourceTagId || i.TagId == targetTagId || i.ImpliedTagId == targetTagId)
            .ToListAsync();
        var moved = implications
            .Select(i => (
                TagId: i.TagId == sourceTagId ? targetTagId : i.TagId,
                ImpliedTagId: i.ImpliedTagId == sourceTagId ? targetTagId : i.ImpliedTagId))
            .Where(i => i.TagId != i.ImpliedTagId)
            .ToHashSet();

        _context.TagImplications.RemoveRange(implications.Where(i => !moved.Contains((i.TagId, i.ImpliedTagId))));
        _context.TagImplications.AddRange(moved
            .Where(i => !implications.Any(existing => existing.TagId == i.TagId && existing.ImpliedTagId == i.ImpliedTagId))
            .Select(i => new TagImplication { TagId = i.TagId, ImpliedTagId = i.ImpliedTagId }));
    }

    public async Task<Result<List<string>>> GetAliasesAsync(int tagId, CancellationToken cancellationToken = default)
    {
        if (!await _context.Tags.AnyAsync(t => t.Id == tagId, cancellationToken))
        {
            return Error.NotFound("Tag not found.");
        }

        return await _context.TagAliases
            .AsNoTracking()
            .Where(a => a.TargetTagId == tagId)
            .OrderBy(a => a.Name)
            .Select(a => a.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<Result> AddAliasAsync(int tagId, string aliasName)
    {
        var name = Tag.NormalizeName(aliasName);
        if (string.IsNullOrWhiteSpace(name))
        {
            return Error.InvalidInput("Alias name cannot be empty.");
        }

        if (!await _context.Tags.AnyAsync(t => t.Id == tagId))
        {
            return Error.NotFound("Tag not found.");
        }

        if (await _context.Tags.AnyAsync(t => t.Name == name))
        {
            return Error.Conflict($"A tag named \"{name}\" exists. Merge it instead.");
        }

        var existing = await _context.TagAliases.Include(a => a.TargetTag).FirstOrDefaultAsync(a => a.Name == name);
        if (existing != null)
        {
            return existing.TargetTagId == tagId
                ? new Ok()
                : Error.Conflict($"\"{name}\" is already an alias of \"{existing.TargetTag.Name}\".");
        }

        _context.TagAliases.Add(new TagAlias { Name = name, TargetTagId = tagId });
        await _context.SaveChangesAsync();
        return new Ok();
    }

    public async Task<Result> RemoveAliasAsync(int tagId, string aliasName)
    {
        var name = Tag.NormalizeName(aliasName);
        var deleted = await _context.TagAliases
            .Where(a => a.TargetTagId == tagId && a.Name == name)
            .ExecuteDeleteAsync();
        return deleted == 0 ? Error.NotFound("Alias not found.") : new Ok();
    }

    private Task<string?> FindAliasTargetNameAsync(string name)
        => _context.TagAliases
            .Where(a => a.Name == name)
            .Select(a => a.TargetTag.Name)
            .FirstOrDefaultAsync();

    public async Task<Result> DeleteTagAsync(int id)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        var impliedTagPostIds = await _context.TagImplications.AnyAsync(i => i.TagId == id)
            ? await _context.PostTags.Where(pt => pt.TagId == id).Select(pt => pt.PostId).Distinct().ToListAsync()
            : [];
        await _context.PostTags.Where(pt => pt.TagId == id).ExecuteDeleteAsync();
        var deleted = await _context.Tags.Where(t => t.Id == id).ExecuteDeleteAsync();
        if (deleted == 0)
        {
            return Error.NotFound("Tag not found.");
        }

        await _context.SyncImpliedTagsAsync(impliedTagPostIds);
        await transaction.CommitAsync();
        return new Ok();
    }

    private static string NormalizeSearchTerm(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return string.Empty;
        }

        return query
            .Replace("sort:usages", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace('*', ' ')
            .Trim();
    }

    private static IOrderedQueryable<Tag> ApplySorting(
        IQueryable<Tag> query,
        string? sortBy,
        string? sortDirection)
    {
        var by = (sortBy ?? string.Empty).Trim().ToLowerInvariant();
        var direction = (sortDirection ?? string.Empty).Trim().ToLowerInvariant();
        var desc = direction != "asc";

        return (by, desc) switch
        {
            ("name", false) => query.OrderBy(t => t.Name).ThenBy(t => t.Id),
            ("name", true) => query.OrderByDescending(t => t.Name).ThenByDescending(t => t.Id),

            ("category", false) => query.OrderBy(t => t.Category).ThenBy(t => t.Name).ThenBy(t => t.Id),
            ("category", true) => query.OrderByDescending(t => t.Category).ThenByDescending(t => t.Name).ThenByDescending(t => t.Id),

            ("usages", false) => query.OrderBy(t => t.PostCount).ThenBy(t => t.Name).ThenBy(t => t.Id),
            ("usages", true) => query.OrderByDescending(t => t.PostCount).ThenBy(t => t.Name).ThenBy(t => t.Id),

            _ => query.OrderByDescending(t => t.PostCount).ThenBy(t => t.Name).ThenBy(t => t.Id),
        };
    }

}
