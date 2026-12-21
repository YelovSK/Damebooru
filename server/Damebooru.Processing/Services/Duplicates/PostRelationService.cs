using Damebooru.Core.Entities;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services.Duplicates;

/// <summary>Records how posts relate: variants of the same picture, or not related at all.</summary>
public class PostRelationService(DamebooruDbContext context)
{
    /// <summary>Puts the posts in one variant group, together with the variants they already have.</summary>
    public async Task<Result> MarkVariantsAsync(IReadOnlyCollection<int> postIds, CancellationToken cancellationToken = default)
    {
        var ids = postIds.Distinct().ToList();
        if (ids.Count < 2)
        {
            return Error.InvalidInput("Select at least two posts.");
        }

        if (await context.Posts.CountAsync(p => ids.Contains(p.Id), cancellationToken) != ids.Count)
        {
            return Error.NotFound("Post not found.");
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await JoinVariantGroupsAsync(ids, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Ok();
    }

    /// <summary>
    /// Marks every given post as not related to the others and to <paramref name="otherPostIds"/>. What isn't related to a post
    /// isn't related to its variants either. Posts that are already variants of each other stay variants.
    /// </summary>
    public Task<Result> MarkNotRelatedAsync(
        IReadOnlyCollection<int> postIds,
        IReadOnlyCollection<int> otherPostIds,
        CancellationToken cancellationToken = default)
        => SetPairsBetweenAsync(postIds, otherPostIds, PostPairStatus.NotRelated, cancellationToken);

    /// <summary>Undoes <see cref="MarkNotRelatedAsync"/> for the same posts, putting them back in the review queue.</summary>
    public Task<Result> ReturnNotRelatedToReviewAsync(
        IReadOnlyCollection<int> postIds,
        IReadOnlyCollection<int> otherPostIds,
        CancellationToken cancellationToken = default)
        => SetPairsBetweenAsync(postIds, otherPostIds, PostPairStatus.Suggested, cancellationToken);

    /// <summary>Takes the posts out of their variant group and puts them back in the review queue with the posts that were in it.</summary>
    public async Task<Result> ReturnVariantsToReviewAsync(IReadOnlyCollection<int> postIds, CancellationToken cancellationToken = default)
    {
        var groups = await context.VariantGroups
            .Where(g => g.Posts.Any(p => postIds.Contains(p.Id)))
            .Select(g => g.Posts.Select(p => p.Id).ToList())
            .ToListAsync(cancellationToken);
        if (groups.Count == 0)
        {
            return Error.NotFound("These posts have no variants.");
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Posts
            .Where(p => postIds.Contains(p.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.VariantGroupId, (int?)null), cancellationToken);
        await SetPairsAsync(groups.SelectMany(group => CrossPairs(group.Intersect(postIds), group)), PostPairStatus.Suggested, cancellationToken);
        await DeleteLeftoverVariantGroupsAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Ok();
    }

    /// <summary>Forgets every "not related" decision, so the next scan can suggest those posts again.</summary>
    public Task<int> ResetNotRelatedAsync(CancellationToken cancellationToken = default)
        => context.PostPairs
            .Where(p => p.Status == PostPairStatus.NotRelated)
            .ExecuteDeleteAsync(cancellationToken);

    internal async Task JoinVariantGroupsAsync(IReadOnlyCollection<int> postIds, CancellationToken cancellationToken)
    {
        var groupIds = await context.Posts
            .Where(p => postIds.Contains(p.Id) && p.VariantGroupId != null)
            .Select(p => p.VariantGroupId!.Value)
            .Distinct()
            .Order()
            .ToListAsync(cancellationToken);

        int targetId;
        if (groupIds.Count > 0)
        {
            targetId = groupIds[0];
        }
        else
        {
            var group = new VariantGroup();
            context.VariantGroups.Add(group);
            await context.SaveChangesAsync(cancellationToken);
            targetId = group.Id;
        }

        await context.Posts
            .Where(p => postIds.Contains(p.Id) || (p.VariantGroupId != null && groupIds.Contains(p.VariantGroupId.Value)))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.VariantGroupId, targetId), cancellationToken);
        await context.PostPairs
            .Where(p => p.PostA.VariantGroupId == targetId && p.PostB.VariantGroupId == targetId)
            .ExecuteDeleteAsync(cancellationToken);
        await DeleteLeftoverVariantGroupsAsync(cancellationToken);
    }

    /// <summary>Deletes groups that no longer hold at least two posts.</summary>
    internal Task DeleteLeftoverVariantGroupsAsync(CancellationToken cancellationToken)
        => context.VariantGroups
            .Where(g => g.Posts.Count < 2)
            .ExecuteDeleteAsync(cancellationToken);

    private async Task<Result> SetPairsBetweenAsync(
        IReadOnlyCollection<int> postIds,
        IReadOnlyCollection<int> otherPostIds,
        PostPairStatus status,
        CancellationToken cancellationToken)
    {
        var allIds = postIds.Union(otherPostIds).ToList();
        if (postIds.Count == 0 || allIds.Count < 2)
        {
            return Error.InvalidInput("Select at least two posts.");
        }

        var variantGroupIds = await context.Posts
            .Where(p => allIds.Contains(p.Id)
                || (p.VariantGroupId != null && p.VariantGroup!.Posts.Any(variant => allIds.Contains(variant.Id))))
            .ToDictionaryAsync(p => p.Id, p => p.VariantGroupId, cancellationToken);
        if (!allIds.All(variantGroupIds.ContainsKey))
        {
            return Error.NotFound("Post not found.");
        }

        var ownGroupIds = postIds.Select(id => variantGroupIds[id]).OfType<int>().ToHashSet();
        var postsWithVariants = variantGroupIds
            .Where(post => postIds.Contains(post.Key) || (post.Value is { } groupId && ownGroupIds.Contains(groupId)))
            .Select(post => post.Key);

        await SetPairsAsync(
            CrossPairs(postsWithVariants, variantGroupIds.Keys)
                .Where(pair => variantGroupIds[pair.A] is not { } groupId || groupId != variantGroupIds[pair.B]),
            status,
            cancellationToken);
        return new Ok();
    }

    private async Task SetPairsAsync(IEnumerable<(int A, int B)> pairs, PostPairStatus status, CancellationToken cancellationToken)
    {
        var wanted = pairs.ToHashSet();
        var postIds = wanted.SelectMany(pair => new[] { pair.A, pair.B }).Distinct().ToList();
        var hashes = await context.Posts
            .Where(p => postIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.PdqHash256, cancellationToken);
        var existing = await context.PostPairs
            .Where(p => postIds.Contains(p.PostAId) && postIds.Contains(p.PostBId))
            .ToDictionaryAsync(p => (p.PostAId, p.PostBId), cancellationToken);

        foreach (var (a, b) in wanted)
        {
            if (!existing.TryGetValue((a, b), out var pair))
            {
                pair = new PostPair { PostAId = a, PostBId = b };
                context.PostPairs.Add(pair);
            }

            pair.Status = status;
            pair.SimilarityPercent = status == PostPairStatus.Suggested
                ? PdqHashMatchHelper.GetSimilarityPercent(hashes[a], hashes[b])
                : null;
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static IEnumerable<(int A, int B)> CrossPairs(IEnumerable<int> postIds, IReadOnlyCollection<int> otherPostIds)
        => postIds
            .SelectMany(id => otherPostIds.Where(other => other != id).Select(other => (Math.Min(id, other), Math.Max(id, other))))
            .Distinct();
}
