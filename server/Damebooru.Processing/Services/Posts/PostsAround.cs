using Damebooru.Core.DTOs;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Services.AutoTagging;
using Damebooru.Processing.Services.Duplicates;

namespace Damebooru.Processing.Services;

/// <param name="PrevIds">Nearest first.</param>
/// <param name="Position">Index of the anchor post in the whole scope, when the scope can tell cheaply.</param>
internal sealed record AroundPostIds(IReadOnlyList<int> PrevIds, IReadOnlyList<int> NextIds, int? Position = null, int? TotalCount = null);

internal static class PostsAround
{
    private const int MaxWindowSize = 100;

    /// <param name="loadIds">Loads up to the given number of IDs on each side of the post.</param>
    public static async Task<Result<PostsAroundDto>> LoadAsync(
        DamebooruDbContext dbContext,
        int postId,
        int window,
        int? before,
        int? after,
        Func<int, Task<Result<AroundPostIds>>> loadIds,
        CancellationToken cancellationToken)
    {
        var beforeSize = Math.Clamp(before ?? window, 1, MaxWindowSize);
        var afterSize = Math.Clamp(after ?? window, 1, MaxWindowSize);

        // One extra ID per side tells whether there is more beyond the window.
        var idsResult = await loadIds(Math.Max(beforeSize, afterSize) + 1);
        if (!idsResult.IsSuccess(out var ids, out var error))
        {
            return error;
        }

        var prevIds = ids.PrevIds.Take(beforeSize).ToList();
        var nextIds = ids.NextIds.Take(afterSize).ToList();
        var postsById = await PostDtoLoader.LoadPostsByIdAsync(dbContext, prevIds.Concat([postId]).Concat(nextIds), cancellationToken);
        if (!postsById.ContainsKey(postId))
        {
            return Error.NotFound("Post not found");
        }

        prevIds.RemoveAll(id => !postsById.ContainsKey(id));
        nextIds.RemoveAll(id => !postsById.ContainsKey(id));
        List<int> itemIds = [.. Enumerable.Reverse(prevIds), postId, .. nextIds];
        var related = await RelatedPosts.LoadAsync(dbContext, itemIds, cancellationToken);
        var autoTagStatuses = await AutoTagStatuses.LoadAsync(dbContext, itemIds, cancellationToken);

        return new PostsAroundDto
        {
            Items = itemIds
                .Select(id => new PostAroundDto
                {
                    Post = postsById[id],
                    Related = related.GetValueOrDefault(id) ?? new RelatedPostsDto(),
                    AutoTagStatus = autoTagStatuses[id],
                })
                .ToList(),
            HasPrevious = ids.PrevIds.Count > beforeSize,
            HasNext = ids.NextIds.Count > afterSize,
            Offset = ids.Position - prevIds.Count,
            TotalCount = ids.TotalCount,
        };
    }
}
