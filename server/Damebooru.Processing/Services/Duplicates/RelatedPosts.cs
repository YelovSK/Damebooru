using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services.Duplicates;

internal static class RelatedPosts
{
    // Deliberately looser than the duplicate threshold so variations of an image show up too.
    private const int MinSimilarityPercent = 36;
    private const int MaxSimilarPosts = 30;

    /// <summary>
    /// Each post's variants, and similar images the user hasn't decided on. Reading every hash in the library is the
    /// slow part and happens once per call, so load many posts together.
    /// </summary>
    public static async Task<Dictionary<int, RelatedPostsDto>> LoadAsync(
        DamebooruDbContext context,
        IReadOnlyCollection<int> postIds,
        CancellationToken cancellationToken)
    {
        var targets = await context.Posts
            .AsNoTracking()
            .Where(p => postIds.Contains(p.Id))
            .Select(p => new { p.Id, p.PdqHash256, p.VariantGroupId })
            .ToListAsync(cancellationToken);

        var groupIds = targets.Where(t => t.VariantGroupId != null).Select(t => t.VariantGroupId).Distinct().ToList();
        var groupMembers = (await context.Posts
                .AsNoTracking()
                .Where(p => groupIds.Contains(p.VariantGroupId))
                .OrderBy(p => p.Id)
                .Select(p => new { p.Id, p.VariantGroupId })
                .ToListAsync(cancellationToken))
            .ToLookup(p => p.VariantGroupId, p => p.Id);

        var notRelatedPairs = await context.PostPairs
            .AsNoTracking()
            .Where(p => p.Status == PostPairStatus.NotRelated && (postIds.Contains(p.PostAId) || postIds.Contains(p.PostBId)))
            .Select(p => new { p.PostAId, p.PostBId })
            .ToListAsync(cancellationToken);
        var notRelatedIds = notRelatedPairs
            .SelectMany(p => new[] { (PostId: p.PostAId, OtherId: p.PostBId), (PostId: p.PostBId, OtherId: p.PostAId) })
            .ToLookup(p => p.PostId, p => p.OtherId);

        var candidates = targets.Any(t => t.PdqHash256 != null)
            ? await LoadImageHashesAsync(context, cancellationToken)
            : [];

        var matches = targets
            .Select(target =>
            {
                var variantIds = target.VariantGroupId == null
                    ? []
                    : groupMembers[target.VariantGroupId].Where(id => id != target.Id).ToList();
                HashSet<int> excludedIds = [target.Id, .. variantIds, .. notRelatedIds[target.Id]];
                return (target.Id, target.PdqHash256, VariantIds: variantIds, Similar: FindSimilar(target.PdqHash256, candidates, excludedIds));
            })
            .ToList();

        var postsById = await LoadPostsAsync(
            context,
            matches.SelectMany(m => m.VariantIds.Concat(m.Similar.Select(s => s.Id))).Distinct().ToList(),
            cancellationToken);

        return matches.ToDictionary(m => m.Id, m => new RelatedPostsDto
        {
            Variants = m.VariantIds.Where(postsById.ContainsKey).Select(id => postsById[id]).ToList(),
            Similar = m.Similar
                .Where(s => postsById.ContainsKey(s.Id))
                .Select(s => postsById[s.Id] with { SimilarityPercent = s.SimilarityPercent })
                .ToList(),
            PdqHash = m.PdqHash256,
        });
    }

    private static List<(int Id, int SimilarityPercent)> FindSimilar(
        string? pdqHash,
        List<(int Id, PdqHashWords Hash)> candidates,
        HashSet<int> excludedIds)
    {
        if (pdqHash == null || !PdqHashMatchHelper.TryParseHex256(pdqHash, out var targetHash))
        {
            return [];
        }

        var similar = new List<(int Id, int SimilarityPercent)>();
        foreach (var (id, hash) in candidates)
        {
            if (PdqHashMatchHelper.TryComputeSimilarity(targetHash, hash, MinSimilarityPercent, out var similarity)
                && !excludedIds.Contains(id))
            {
                similar.Add((id, similarity));
            }
        }

        return similar
            .OrderByDescending(s => s.SimilarityPercent)
            .ThenBy(s => s.Id)
            .Take(MaxSimilarPosts)
            .ToList();
    }

    private static async Task<List<(int Id, PdqHashWords Hash)>> LoadImageHashesAsync(DamebooruDbContext context, CancellationToken cancellationToken)
    {
        var rows = await context.Posts
            .AsNoTracking()
            .Where(p => p.ContentType.StartsWith("image/") && !string.IsNullOrEmpty(p.PdqHash256))
            .Select(p => new { p.Id, p.PdqHash256 })
            .ToListAsync(cancellationToken);

        var hashes = new List<(int Id, PdqHashWords Hash)>(rows.Count);
        foreach (var row in rows)
        {
            if (PdqHashMatchHelper.TryParseHex256(row.PdqHash256!, out var hash))
            {
                hashes.Add((row.Id, hash));
            }
        }

        return hashes;
    }

    private static Task<Dictionary<int, RelatedPostDto>> LoadPostsAsync(DamebooruDbContext context, List<int> ids, CancellationToken cancellationToken)
        => context.Posts
            .AsNoTracking()
            // EF.Parameter sends the possibly long list as one parameter instead of one each.
            .Where(p => EF.Parameter(ids).Contains(p.Id))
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
            .ToDictionaryAsync(p => p.Id, cancellationToken);
}
