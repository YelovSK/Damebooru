using Damebooru.Core.DTOs;
using Damebooru.Core.Results;
using Damebooru.Data;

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
        if (!idsResult.IsSuccess)
        {
            return Result<PostsAroundDto>.Failure(
                idsResult.Error ?? OperationError.InvalidInput,
                idsResult.Message ?? "Failed to load surrounding posts.");
        }

        var ids = idsResult.Value!;
        var prevIds = ids.PrevIds.Take(beforeSize).ToList();
        var nextIds = ids.NextIds.Take(afterSize).ToList();
        var postsById = await PostDtoLoader.LoadPostsByIdAsync(dbContext, prevIds.Concat([postId]).Concat(nextIds), cancellationToken);
        if (!postsById.TryGetValue(postId, out var currentPost))
        {
            return Result<PostsAroundDto>.Failure(OperationError.NotFound, "Post not found");
        }

        var prevItems = prevIds.Where(postsById.ContainsKey).Select(id => postsById[id]).ToList();
        var nextItems = nextIds.Where(postsById.ContainsKey).Select(id => postsById[id]).ToList();

        return Result<PostsAroundDto>.Success(new PostsAroundDto
        {
            Items = [.. Enumerable.Reverse(prevItems), currentPost, .. nextItems],
            HasPrevious = ids.PrevIds.Count > beforeSize,
            HasNext = ids.NextIds.Count > afterSize,
            Offset = ids.Position - prevItems.Count,
            TotalCount = ids.TotalCount,
        });
    }
}
