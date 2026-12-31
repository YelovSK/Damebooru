using Damebooru.Core.DTOs;
using Damebooru.Core.Results;

namespace Damebooru.Processing.Services.AutoTagging;

public sealed class PostAutoTaggingService(
    BooruTaggingService taggingService,
    PostReadService postReadService,
    AutoTagConfigurationValidator configurationValidator)
{
    public async Task<Result<AutoTagPostResultDto>> AutoTagAsync(int postId, CancellationToken cancellationToken = default)
    {
        if (await configurationValidator.ValidateAsync(cancellationToken) is Error configError)
        {
            return configError;
        }

        var tagged = await taggingService.TagAsync(postId, refresh: true, cancellationToken: cancellationToken);
        if (!tagged.IsSuccess(out var result, out var error))
        {
            return error;
        }

        if (await postReadService.GetPostAsync(postId, cancellationToken) is not PostDto post)
        {
            return Error.NotFound("Post not found after auto-tagging.");
        }

        return new AutoTagPostResultDto
        {
            HasMatch = result.HasMatch,
            AddedTags = result.AddedTags,
            RemovedTags = result.RemovedTags,
            UpdatedTagCategories = result.UpdatedTagCategories,
            AddedSources = result.AddedSources,
            Failure = result.Failure?.Message,
            Post = post,
        };
    }
}
