using System.Linq.Expressions;
using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Data;
using Damebooru.Processing.Pipeline;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Extensions;

public static class PostQueryExtensions
{
    public static IQueryable<PostDto> SelectListItems(this IQueryable<Post> query)
        => query
            .Select(p => new PostDto
            {
                Id = p.Id,
                ContentHash = p.ContentHash,
                SizeBytes = p.SizeBytes,
                Width = p.Width,
                Height = p.Height,
                ContentType = p.ContentType,
                ImportDate = p.ImportDate,
                FileModifiedDate = p.FileModifiedDate,
                IsFavorite = p.IsFavorite,
                PostFiles = p.PostFiles
                    .OrderBy(pf => pf.Id)
                    .Select(pf => new PostFileDto
                    {
                        LibraryId = pf.LibraryId,
                        RelativePath = pf.RelativePath,
                        FileModifiedDate = pf.FileModifiedDate,
                    })
                    .ToList(),
            });

    public static async Task<IQueryable<Post>> WhereSortedAsync(
        this IQueryable<Post> query,
        DamebooruDbContext context,
        CancellationToken cancellationToken = default)
    {
        var inboxLibraryIds = await context.Libraries
            .AsNoTracking()
            .Where(l => l.Kind == LibraryKind.Inbox)
            .Select(l => l.Id)
            .ToListAsync(cancellationToken);

        if (inboxLibraryIds.Count == 0)
        {
            return query;
        }

        // Excluding inbox-only posts lets SQLite materialize the small inbox set once instead of
        // probing PostFiles for every post. Relies on the invariant that every post has a file.
        var inboxOnlyPostIds = context.PostFiles
            .Where(pf => inboxLibraryIds.Contains(pf.LibraryId))
            .Select(pf => pf.PostId)
            .Distinct()
            .Where(postId => !context.PostFiles.Any(pf => pf.PostId == postId && !inboxLibraryIds.Contains(pf.LibraryId)));

        return query.Where(p => !inboxOnlyPostIds.Contains(p.Id));
    }

    public static IQueryable<Post> WhereInInbox(this IQueryable<Post> query)
        => query.Where(p => p.PostFiles.Any(pf => pf.Library.Kind == LibraryKind.Inbox));

    public static IQueryable<Post> WhereInboxOnly(this IQueryable<Post> query)
        => query.Where(p => !p.PostFiles.Any(pf => pf.Library.Kind != LibraryKind.Inbox));

    public static IOrderedQueryable<Post> OrderByNewest(this IQueryable<Post> query) => query
            .OrderByDescending(p => p.FileModifiedDate)
            .ThenByDescending(p => p.Id);

    public static IOrderedQueryable<Post> OrderByOldest(this IQueryable<Post> query) => query
            .OrderBy(p => p.FileModifiedDate)
            .ThenBy(p => p.Id);

    public static IOrderedQueryable<Post> ApplySorting(this IQueryable<Post> query, SearchQuery searchQuery)
        => query.ApplySorting(searchQuery.SortField, searchQuery.SortDirection, searchQuery.RandomSeed);

    /// <summary>
    /// A shuffle the seed fixes, so every page and prev/next agree on one order: x = (id * a + seed) mod 2^31,
    /// then x xor (x >> 16), times b, mod 2^31. SQLite has no xor, so it is spelled (x | y) - (x & y). Every step
    /// stays below 2^63, because SQLite turns overflowing integers into floats.
    /// </summary>
    public static Expression<Func<Post, long>> RandomOrderKey(int seed)
        => p => ((((p.Id * 1103515245L + seed) % 2147483648L) | ((p.Id * 1103515245L + seed) % 2147483648L / 65536))
                - (((p.Id * 1103515245L + seed) % 2147483648L) & ((p.Id * 1103515245L + seed) % 2147483648L / 65536)))
            * 747796405L % 2147483648L;

    public static IOrderedQueryable<Post> ApplySorting(
        this IQueryable<Post> query,
        SearchSortField sortField,
        SearchSortDirection sortDirection,
        int randomSeed)
    {
        return (sortField, sortDirection) switch
        {
            (SearchSortField.Random, SearchSortDirection.Asc) => query
                .OrderBy(RandomOrderKey(randomSeed))
                .ThenBy(p => p.Id),
            (SearchSortField.Random, SearchSortDirection.Desc) => query
                .OrderByDescending(RandomOrderKey(randomSeed))
                .ThenByDescending(p => p.Id),

            (SearchSortField.FileModifiedDate, SearchSortDirection.Asc) => query
                .OrderBy(p => p.FileModifiedDate)
                .ThenBy(p => p.Id),
            (SearchSortField.FileModifiedDate, SearchSortDirection.Desc) => query
                .OrderByDescending(p => p.FileModifiedDate)
                .ThenByDescending(p => p.Id),

            (SearchSortField.ImportDate, SearchSortDirection.Asc) => query
                .OrderBy(p => p.ImportDate)
                .ThenBy(p => p.Id),
            (SearchSortField.ImportDate, SearchSortDirection.Desc) => query
                .OrderByDescending(p => p.ImportDate)
                .ThenByDescending(p => p.Id),

            (SearchSortField.TagCount, SearchSortDirection.Asc) => query
                .OrderBy(p => p.PostTags.Select(pt => pt.TagId).Distinct().Count())
                .ThenBy(p => p.Id),
            (SearchSortField.TagCount, SearchSortDirection.Desc) => query
                .OrderByDescending(p => p.PostTags.Select(pt => pt.TagId).Distinct().Count())
                .ThenByDescending(p => p.Id),

            (SearchSortField.Width, SearchSortDirection.Asc) => query
                .OrderBy(p => p.Width)
                .ThenBy(p => p.Id),
            (SearchSortField.Width, SearchSortDirection.Desc) => query
                .OrderByDescending(p => p.Width)
                .ThenByDescending(p => p.Id),

            (SearchSortField.Height, SearchSortDirection.Asc) => query
                .OrderBy(p => p.Height)
                .ThenBy(p => p.Id),
            (SearchSortField.Height, SearchSortDirection.Desc) => query
                .OrderByDescending(p => p.Height)
                .ThenByDescending(p => p.Id),

            (SearchSortField.SizeBytes, SearchSortDirection.Asc) => query
                .OrderBy(p => p.SizeBytes)
                .ThenBy(p => p.Id),
            (SearchSortField.SizeBytes, SearchSortDirection.Desc) => query
                .OrderByDescending(p => p.SizeBytes)
                .ThenByDescending(p => p.Id),

            (SearchSortField.Id, SearchSortDirection.Asc) => query.OrderBy(p => p.Id),
            (SearchSortField.Id, SearchSortDirection.Desc) => query.OrderByDescending(p => p.Id),

            _ => query.OrderByNewest()
        };
    }
}
