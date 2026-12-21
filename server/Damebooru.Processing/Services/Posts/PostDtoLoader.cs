using Damebooru.Core.DTOs;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services;

internal static class PostDtoLoader
{
    public static async Task<PostDto?> LoadPostAsync(
        DamebooruDbContext dbContext,
        int id,
        CancellationToken cancellationToken)
    {
        var postsById = await LoadPostsByIdAsync(dbContext, [id], cancellationToken);
        return postsById.GetValueOrDefault(id);
    }

    public static async Task<Dictionary<int, PostDto>> LoadPostsByIdAsync(
        DamebooruDbContext dbContext,
        IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return [];
        }

        var posts = await dbContext.Posts
            .AsNoTracking()
            .AsSplitQuery()
            .Include(p => p.PostFiles)
                .ThenInclude(pf => pf.Library)
            .Include(p => p.Sources)
            .Include(p => p.PostTags)
                .ThenInclude(pt => pt.Tag)
            .Where(p => idList.Contains(p.Id))
            .ToListAsync(cancellationToken);

        var betterCopies = (await BetterCopies.Steps(dbContext)
                .AsNoTracking()
                .Where(step => idList.Contains(step.Scan.PostId))
                .Select(step => new
                {
                    step.Scan.PostId,
                    Copy = new BetterCopyDto
                    {
                        Provider = step.Provider,
                        Url = step.Scan.Candidates
                            .Where(candidate => candidate.Provider == step.Provider && candidate.ExternalPostId == step.ExternalPostId)
                            .Select(candidate => candidate.CanonicalUrl)
                            .FirstOrDefault() ?? string.Empty,
                        Width = step.FileWidth!.Value,
                        Height = step.FileHeight!.Value,
                        SizeBytes = step.FileSizeBytes,
                    },
                })
                .ToListAsync(cancellationToken))
            .ToLookup(row => row.PostId, row => row.Copy);

        var variantCounts = await dbContext.Posts
            .Where(p => idList.Contains(p.Id) && p.VariantGroupId != null)
            .Select(p => new { p.Id, Count = p.VariantGroup!.Posts.Count - 1 })
            .ToDictionaryAsync(p => p.Id, p => p.Count, cancellationToken);

        return posts.ToDictionary(p => p.Id, p =>
        {
            var dto = PostDto.FromPost(p);
            dto.BetterCopies = betterCopies[p.Id].OrderByDescending(copy => (long)copy.Width * copy.Height).ToList();
            dto.VariantCount = variantCounts.GetValueOrDefault(p.Id);
            return dto;
        });
    }
}
