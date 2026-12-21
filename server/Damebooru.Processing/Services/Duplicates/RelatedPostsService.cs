using System.Linq.Expressions;
using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services.Duplicates;

public class RelatedPostsService(DamebooruDbContext context)
{
    // Deliberately looser than the duplicate threshold so variations of an image show up too.
    private const int MinSimilarityPercent = 36;
    private const int MaxSimilarPosts = 30;

    /// <summary>The post's variants, and similar images the user hasn't decided on.</summary>
    public async Task<Result<RelatedPostsDto>> GetRelatedPostsAsync(int postId, CancellationToken cancellationToken = default)
    {
        var target = await context.Posts
            .AsNoTracking()
            .Where(p => p.Id == postId)
            .Select(p => new { p.PdqHash256, p.VariantGroupId })
            .FirstOrDefaultAsync(cancellationToken);
        if (target == null)
        {
            return Error.NotFound("Post not found");
        }

        var variants = target.VariantGroupId is { } groupId
            ? await LoadAsync(p => p.VariantGroupId == groupId && p.Id != postId, cancellationToken)
            : [];

        return new RelatedPostsDto
        {
            Variants = variants.OrderBy(p => p.Id).ToList(),
            Similar = await GetSimilarPostsAsync(postId, target.PdqHash256, variants.Select(p => p.Id), cancellationToken),
            PdqHash = target.PdqHash256,
        };
    }

    private async Task<List<RelatedPostDto>> GetSimilarPostsAsync(
        int postId,
        string? pdqHash,
        IEnumerable<int> variantIds,
        CancellationToken cancellationToken)
    {
        if (pdqHash == null || !PdqHashMatchHelper.TryParseHex256(pdqHash, out var targetHash))
        {
            return [];
        }

        var decidedIds = await context.PostPairs
            .Where(p => p.Status == PostPairStatus.NotRelated && (p.PostAId == postId || p.PostBId == postId))
            .Select(p => p.PostAId == postId ? p.PostBId : p.PostAId)
            .ToHashSetAsync(cancellationToken);
        decidedIds.UnionWith(variantIds);

        var candidates = await context.Posts
            .AsNoTracking()
            .Where(p => p.Id != postId && p.ContentType.StartsWith("image/") && !string.IsNullOrEmpty(p.PdqHash256))
            .Select(p => new { p.Id, p.PdqHash256 })
            .ToListAsync(cancellationToken);

        var similarityById = new Dictionary<int, int>();
        foreach (var candidate in candidates)
        {
            if (!decidedIds.Contains(candidate.Id)
                && PdqHashMatchHelper.TryParseHex256(candidate.PdqHash256!, out var candidateHash)
                && PdqHashMatchHelper.TryComputeSimilarity(targetHash, candidateHash, MinSimilarityPercent, out var similarity))
            {
                similarityById[candidate.Id] = similarity;
            }
        }

        var matchIds = similarityById
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key)
            .Take(MaxSimilarPosts)
            .Select(pair => pair.Key)
            .ToList();
        var posts = await LoadAsync(p => matchIds.Contains(p.Id), cancellationToken);
        foreach (var post in posts)
        {
            post.SimilarityPercent = similarityById[post.Id];
        }

        return posts.OrderBy(p => matchIds.IndexOf(p.Id)).ToList();
    }

    private Task<List<RelatedPostDto>> LoadAsync(Expression<Func<Post, bool>> filter, CancellationToken cancellationToken)
        => context.Posts
            .AsNoTracking()
            .Where(filter)
            .Select(p => new RelatedPostDto
            {
                Id = p.Id,
                LibraryId = p.PostFiles.OrderBy(pf => pf.Id).Select(pf => pf.LibraryId).FirstOrDefault(),
                LibraryName = p.PostFiles.OrderBy(pf => pf.Id).Select(pf => pf.Library.Name).FirstOrDefault() ?? string.Empty,
                RelativePath = p.PostFiles.OrderBy(pf => pf.Id).Select(pf => pf.RelativePath).FirstOrDefault() ?? string.Empty,
                ContentHash = p.ContentHash,
                Width = p.Width,
                Height = p.Height,
                SizeBytes = p.SizeBytes,
                ContentType = p.ContentType,
            })
            .ToListAsync(cancellationToken);
}
