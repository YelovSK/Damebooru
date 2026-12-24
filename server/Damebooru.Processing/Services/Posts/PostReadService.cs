using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Damebooru.Core.Entities;
using Damebooru.Core.DTOs;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Extensions;
using Damebooru.Processing.Pipeline;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services;

public class PostReadService
{
    private const int MaxPageSize = 500;

    private readonly DamebooruDbContext _context;

    public PostReadService(DamebooruDbContext context)
    {
        _context = context;
    }

    public async Task<Result<PostListDto>> GetPostsAsync(string? tags, int offset, int limit, CancellationToken cancellationToken)
    {
        if (offset < 0) offset = 0;
        if (limit < 1) limit = 20;
        if (limit > MaxPageSize) limit = MaxPageSize;

        var parsedQuery = QueryParser.Parse(tags ?? string.Empty);
        var query = await ApplySearchFiltersAsync(_context.Posts.AsNoTracking(), parsedQuery, cancellationToken);
        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .ApplySorting(parsedQuery)
            .Skip(offset)
            .Take(limit)
            .SelectListItems()
            .ToListAsync(cancellationToken);

        foreach (var item in items)
        {
            var displayFile = item.PostFiles.FirstOrDefault();
            item.LibraryId = displayFile?.LibraryId ?? 0;
            item.RelativePath = displayFile?.RelativePath ?? string.Empty;
        }

        return new PostListDto
        {
            Items = items,
            TotalCount = totalCount,
            Offset = offset,
            Limit = limit
        };
    }

    public async Task<Result<PostDto>> GetPostAsync(int id, CancellationToken cancellationToken)
    {
        var post = await PostDtoLoader.LoadPostAsync(_context, id, cancellationToken);
        if (post == null)
        {
            return Error.NotFound("Post not found");
        }

        return post;
    }

    public Task<Result<PostsAroundDto>> GetPostsAroundAsync(
        int id,
        string? tags,
        int window,
        int? before,
        int? after,
        CancellationToken cancellationToken)
        => PostsAround.LoadAsync(
            _context,
            id,
            window,
            before,
            after,
            idWindowSize => GetPostIdsAroundAsync(id, tags, idWindowSize, cancellationToken),
            cancellationToken);

    private async Task<Result<AroundPostIds>> GetPostIdsAroundAsync(
        int id,
        string? tags,
        int windowSize,
        CancellationToken cancellationToken)
    {
        var parsedQuery = QueryParser.Parse(tags ?? string.Empty);

        var current = await _context.Posts
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new AnchorPost(
                p.Id,
                p.FileModifiedDate,
                p.ImportDate,
                p.Width,
                p.Height,
                p.SizeBytes,
                p.PostTags.Select(pt => pt.TagId).Distinct().Count()))
            .FirstOrDefaultAsync(cancellationToken);

        if (current == null)
        {
            return Error.NotFound("Post not found");
        }

        if (parsedQuery.SortField == SearchSortField.Random)
        {
            current = current with
            {
                RandomKey = await _context.Posts
                    .Where(p => p.Id == id)
                    .Select(PostQueryExtensions.RandomOrderKey(parsedQuery.RandomSeed))
                    .FirstAsync(cancellationToken),
            };
        }

        var query = await ApplySearchFiltersAsync(_context.Posts.AsNoTracking(), parsedQuery, cancellationToken);
        var isAsc = parsedQuery.SortDirection == SearchSortDirection.Asc;
        var prevQuery = isAsc
            ? FilterBeforeInAscendingOrder(query, parsedQuery, current)
            : FilterAfterInAscendingOrder(query, parsedQuery, current);
        var nextQuery = isAsc
            ? FilterAfterInAscendingOrder(query, parsedQuery, current)
            : FilterBeforeInAscendingOrder(query, parsedQuery, current);
        var reverseDirection = isAsc ? SearchSortDirection.Desc : SearchSortDirection.Asc;

        var prevIds = await prevQuery
            .ApplySorting(parsedQuery.SortField, reverseDirection, parsedQuery.RandomSeed)
            .Select(p => p.Id)
            .Take(windowSize)
            .ToListAsync(cancellationToken);

        var nextIds = await nextQuery
            .ApplySorting(parsedQuery)
            .Select(p => p.Id)
            .Take(windowSize)
            .ToListAsync(cancellationToken);

        return new AroundPostIds(prevIds, nextIds);
    }

    private static IQueryable<Post> FilterBeforeInAscendingOrder(IQueryable<Post> query, SearchQuery searchQuery, AnchorPost current)
    {
        return searchQuery.SortField switch
        {
            SearchSortField.Random => query.Where(CompareToAnchor(PostQueryExtensions.RandomOrderKey(searchQuery.RandomSeed), current, before: true)),
            SearchSortField.FileModifiedDate => query.Where(p =>
                p.FileModifiedDate < current.FileModifiedDate
                || (p.FileModifiedDate == current.FileModifiedDate && p.Id < current.Id)),
            SearchSortField.ImportDate => query.Where(p =>
                p.ImportDate < current.ImportDate
                || (p.ImportDate == current.ImportDate && p.Id < current.Id)),
            SearchSortField.TagCount => query.Where(p =>
                p.PostTags.Select(pt => pt.TagId).Distinct().Count() < current.TagCount
                || (p.PostTags.Select(pt => pt.TagId).Distinct().Count() == current.TagCount && p.Id < current.Id)),
            SearchSortField.Width => current.Width == null
                ? query.Where(p => p.Width == null && p.Id < current.Id)
                : query.Where(p => p.Width == null || p.Width < current.Width || (p.Width == current.Width && p.Id < current.Id)),
            SearchSortField.Height => current.Height == null
                ? query.Where(p => p.Height == null && p.Id < current.Id)
                : query.Where(p => p.Height == null || p.Height < current.Height || (p.Height == current.Height && p.Id < current.Id)),
            SearchSortField.SizeBytes => query.Where(p =>
                p.SizeBytes < current.SizeBytes
                || (p.SizeBytes == current.SizeBytes && p.Id < current.Id)),
            SearchSortField.Id => query.Where(p => p.Id < current.Id),
            _ => query.Where(p =>
                p.FileModifiedDate < current.FileModifiedDate
                || (p.FileModifiedDate == current.FileModifiedDate && p.Id < current.Id)),
        };
    }

    private static IQueryable<Post> FilterAfterInAscendingOrder(IQueryable<Post> query, SearchQuery searchQuery, AnchorPost current)
    {
        return searchQuery.SortField switch
        {
            SearchSortField.Random => query.Where(CompareToAnchor(PostQueryExtensions.RandomOrderKey(searchQuery.RandomSeed), current, before: false)),
            SearchSortField.FileModifiedDate => query.Where(p =>
                p.FileModifiedDate > current.FileModifiedDate
                || (p.FileModifiedDate == current.FileModifiedDate && p.Id > current.Id)),
            SearchSortField.ImportDate => query.Where(p =>
                p.ImportDate > current.ImportDate
                || (p.ImportDate == current.ImportDate && p.Id > current.Id)),
            SearchSortField.TagCount => query.Where(p =>
                p.PostTags.Select(pt => pt.TagId).Distinct().Count() > current.TagCount
                || (p.PostTags.Select(pt => pt.TagId).Distinct().Count() == current.TagCount && p.Id > current.Id)),
            SearchSortField.Width => current.Width == null
                ? query.Where(p => (p.Width == null && p.Id > current.Id) || p.Width != null)
                : query.Where(p => p.Width > current.Width || (p.Width == current.Width && p.Id > current.Id)),
            SearchSortField.Height => current.Height == null
                ? query.Where(p => (p.Height == null && p.Id > current.Id) || p.Height != null)
                : query.Where(p => p.Height > current.Height || (p.Height == current.Height && p.Id > current.Id)),
            SearchSortField.SizeBytes => query.Where(p =>
                p.SizeBytes > current.SizeBytes
                || (p.SizeBytes == current.SizeBytes && p.Id > current.Id)),
            SearchSortField.Id => query.Where(p => p.Id > current.Id),
            _ => query.Where(p =>
                p.FileModifiedDate > current.FileModifiedDate
                || (p.FileModifiedDate == current.FileModifiedDate && p.Id > current.Id)),
        };
    }

    /// <summary>Orders by the key, then by ID like every sort does.</summary>
    private static Expression<Func<Post, bool>> CompareToAnchor(Expression<Func<Post, long>> key, AnchorPost current, bool before)
    {
        var anchorKey = Expression.Constant(current.RandomKey);
        var id = Expression.Property(key.Parameters[0], nameof(Post.Id));
        var anchorId = Expression.Constant(current.Id);
        var body = Expression.OrElse(
            before ? Expression.LessThan(key.Body, anchorKey) : Expression.GreaterThan(key.Body, anchorKey),
            Expression.AndAlso(
                Expression.Equal(key.Body, anchorKey),
                before ? Expression.LessThan(id, anchorId) : Expression.GreaterThan(id, anchorId)));
        return Expression.Lambda<Func<Post, bool>>(body, key.Parameters);
    }

    private sealed record AnchorPost(
        int Id,
        DateTime FileModifiedDate,
        DateTime ImportDate,
        int? Width,
        int? Height,
        long SizeBytes,
        int TagCount)
    {
        public long RandomKey { get; init; }
    }

    public async Task<Result<PostAuditListDto>> GetPostAuditAsync(int postId, long? beforeId, int take, CancellationToken cancellationToken)
    {
        var postExists = await _context.Posts
            .AsNoTracking()
            .AnyAsync(p => p.Id == postId, cancellationToken);
        if (!postExists)
        {
            return Error.NotFound("Post not found");
        }

        var normalizedTake = Math.Clamp(take, 1, 200);

        var query = _context.PostAuditEntries
            .AsNoTracking()
            .Where(e => e.PostId == postId);

        if (beforeId.HasValue)
        {
            query = query.Where(e => e.Id < beforeId.Value);
        }

        var items = await query
            .OrderByDescending(e => e.Id)
            .Take(normalizedTake + 1)
            .Select(e => new PostAuditEntryDto
            {
                Id = e.Id,
                OccurredAtUtc = e.OccurredAtUtc,
                Entity = e.Entity,
                Operation = e.Operation,
                Field = e.Field,
                OldValue = e.OldValue,
                NewValue = e.NewValue,
            })
            .ToListAsync(cancellationToken);

        var hasMore = items.Count > normalizedTake;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        return new PostAuditListDto
        {
            Items = items,
            HasMore = hasMore,
        };
    }

    private async Task<IQueryable<Post>> ApplySearchFiltersAsync(IQueryable<Post> query, SearchQuery parsedQuery, CancellationToken cancellationToken)
    {
        var tagIds = await ResolveTagTermsAsync(
            parsedQuery.IncludedTags.Concat(parsedQuery.ExcludedTags).Concat(parsedQuery.AnyOfTags),
            cancellationToken);

        foreach (var term in parsedQuery.IncludedTags)
        {
            var ids = tagIds[Tag.NormalizeName(term)];
            if (ids.Count == 0)
            {
                return query.Where(_ => false);
            }

            query = query.Where(HasAnyTag(ids));
        }

        foreach (var term in parsedQuery.ExcludedTags)
        {
            var ids = tagIds[Tag.NormalizeName(term)];
            if (ids.Count > 0)
            {
                var hasAnyTag = HasAnyTag(ids);
                query = query.Where(Expression.Lambda<Func<Post, bool>>(Expression.Not(hasAnyTag.Body), hasAnyTag.Parameters));
            }
        }

        if (parsedQuery.AnyOfTags.Count > 0)
        {
            var ids = parsedQuery.AnyOfTags.SelectMany(term => tagIds[Tag.NormalizeName(term)]).Distinct().ToList();
            if (ids.Count == 0)
            {
                return query.Where(_ => false);
            }

            query = query.Where(HasAnyTag(ids));
        }

        if (parsedQuery.IncludedMediaTypes.Count > 0)
        {
            var includeImage = parsedQuery.IncludedMediaTypes.Contains(PostMediaType.Image);
            var includeAnimation = parsedQuery.IncludedMediaTypes.Contains(PostMediaType.Animation);
            var includeVideo = parsedQuery.IncludedMediaTypes.Contains(PostMediaType.Video);

            query = query.Where(p =>
                (includeImage && p.ContentType.StartsWith("image/") && p.ContentType != "image/gif")
                || (includeAnimation && p.ContentType == "image/gif")
                || (includeVideo && p.ContentType.StartsWith("video/")));
        }

        if (parsedQuery.ExcludedMediaTypes.Count > 0)
        {
            if (parsedQuery.ExcludedMediaTypes.Contains(PostMediaType.Image))
            {
                query = query.Where(p => !(p.ContentType.StartsWith("image/") && p.ContentType != "image/gif"));
            }

            if (parsedQuery.ExcludedMediaTypes.Contains(PostMediaType.Animation))
            {
                query = query.Where(p => p.ContentType != "image/gif");
            }

            if (parsedQuery.ExcludedMediaTypes.Contains(PostMediaType.Video))
            {
                query = query.Where(p => !p.ContentType.StartsWith("video/"));
            }
        }

        query = WhereInRange(query, parsedQuery.TagCount, p => p.PostTags.Select(pt => pt.TagId).Distinct().Count());
        query = WhereInRange(query, parsedQuery.Width, p => p.Width);
        query = WhereInRange(query, parsedQuery.Height, p => p.Height);
        query = WhereInRange(query, parsedQuery.Ratio, p => (double?)p.Width / p.Height);
        query = WhereInRange(query, parsedQuery.SizeBytes, p => p.SizeBytes);
        query = WhereInRange(query, parsedQuery.FileModifiedDate, p => p.FileModifiedDate);
        query = WhereInRange(query, parsedQuery.ImportDate, p => p.ImportDate);

        if (parsedQuery.IncludedRatings.Count > 0)
        {
            var ratings = parsedQuery.IncludedRatings.ToList();
            query = query.Where(p => ratings.Contains(p.Rating));
        }

        if (parsedQuery.ExcludedRatings.Count > 0)
        {
            var ratings = parsedQuery.ExcludedRatings.ToList();
            query = query.Where(p => !ratings.Contains(p.Rating));
        }

        if (parsedQuery.FavoriteFilter.HasValue)
        {
            var isFavorite = parsedQuery.FavoriteFilter.Value;
            query = query.Where(p => p.IsFavorite == isFavorite);
        }

        if (parsedQuery.BetterCopyFilter is { } hasBetterCopy)
        {
            var betterCopySteps = BetterCopies.Steps(_context);
            query = query.Where(p => betterCopySteps.Any(step => step.Scan.PostId == p.Id) == hasBetterCopy);
        }

        query = parsedQuery.InboxFilter
            ? query.WhereInInbox()
            : await query.WhereSortedAsync(_context, cancellationToken);

        foreach (var filename in parsedQuery.IncludedFilenames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var pattern = LikePatterns.Contains(filename, questionMarkWildcard: true);
            query = query.Where(p => p.PostFiles.Any(pf => EF.Functions.Like(pf.RelativePath, pattern, LikePatterns.EscapeCharacter)));
        }

        foreach (var filename in parsedQuery.ExcludedFilenames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var pattern = LikePatterns.Contains(filename, questionMarkWildcard: true);
            query = query.Where(p => !p.PostFiles.Any(pf => EF.Functions.Like(pf.RelativePath, pattern, LikePatterns.EscapeCharacter)));
        }

        foreach (var source in parsedQuery.IncludedSources)
        {
            if (IsNoneSource(source))
            {
                query = query.Where(p => !p.Sources.Any());
                continue;
            }

            var pattern = LikePatterns.Contains(source);
            query = query.Where(p => p.Sources.Any(s => EF.Functions.Like(s.Url, pattern, LikePatterns.EscapeCharacter)));
        }

        foreach (var source in parsedQuery.ExcludedSources)
        {
            if (IsNoneSource(source))
            {
                query = query.Where(p => p.Sources.Any());
                continue;
            }

            var pattern = LikePatterns.Contains(source);
            query = query.Where(p => !p.Sources.Any(s => EF.Functions.Like(s.Url, pattern, LikePatterns.EscapeCharacter)));
        }

        return query;
    }

    /// <summary>
    /// Maps each normalized term to the IDs of the tags it means: the alias-resolved tag for a plain name,
    /// every matching tag for a name with *. An empty list means nothing matched.
    /// </summary>
    private async Task<Dictionary<string, List<int>>> ResolveTagTermsAsync(IEnumerable<string> rawTerms, CancellationToken cancellationToken)
    {
        var terms = rawTerms.Select(Tag.NormalizeName).Distinct().ToList();
        var result = new Dictionary<string, List<int>>();

        var names = terms.Where(term => !term.Contains('*')).ToList();
        if (names.Count > 0)
        {
            var canonicalNames = await TagResolver.CanonicalNamesAsync(_context, names, cancellationToken);
            var canonicalList = canonicalNames.Values.Distinct().ToList();
            var idsByName = await _context.Tags
                .Where(t => canonicalList.Contains(t.Name))
                .Select(t => new { t.Name, t.Id })
                .ToDictionaryAsync(t => t.Name, t => t.Id, cancellationToken);

            foreach (var name in names)
            {
                result[name] = idsByName.TryGetValue(canonicalNames[name], out var id) ? [id] : [];
            }
        }

        foreach (var term in terms.Where(term => term.Contains('*')))
        {
            var pattern = LikePatterns.FromWildcards(term);
            result[term] = await _context.Tags
                .Where(t => EF.Functions.Like(t.Name, pattern, LikePatterns.EscapeCharacter))
                .Select(t => t.Id)
                .ToListAsync(cancellationToken);
        }

        return result;
    }

    private Expression<Func<Post, bool>> HasAnyTag(List<int> ids)
    {
        if (ids.Count == 1)
        {
            var id = ids[0];
            return p => p.PostTags.Any(pt => pt.TagId == id);
        }

        // A wildcard can match thousands of tags. EF.Parameter sends them as one parameter instead of one each.
        var postIds = _context.PostTags
            .Where(pt => EF.Parameter(ids).Contains(pt.TagId))
            .Select(pt => pt.PostId);
        return p => postIds.Contains(p.Id);
    }

    private static IQueryable<Post> WhereInRange<T, TValue>(IQueryable<Post> query, SearchRange<T>? range, Expression<Func<Post, TValue>> value)
        where T : struct, IComparable<T>
    {
        if (range?.From is { } from)
        {
            query = query.Where(Compare(value, ExpressionType.GreaterThanOrEqual, (TValue)(object)from));
        }

        if (range?.Before is { } before)
        {
            query = query.Where(Compare(value, ExpressionType.LessThan, (TValue)(object)before));
        }

        return query;
    }

    private static Expression<Func<Post, bool>> Compare<TValue>(Expression<Func<Post, TValue>> value, ExpressionType comparison, TValue bound)
    {
        // Read the bound from a captured box, so EF sends it as a parameter rather than inlining a literal.
        var parameter = Expression.Field(Expression.Constant(new StrongBox<TValue>(bound)), nameof(StrongBox<TValue>.Value));
        return Expression.Lambda<Func<Post, bool>>(Expression.MakeBinary(comparison, value.Body, parameter), value.Parameters);
    }

    private static bool IsNoneSource(string source) => source.Equals("none", StringComparison.OrdinalIgnoreCase);
}
