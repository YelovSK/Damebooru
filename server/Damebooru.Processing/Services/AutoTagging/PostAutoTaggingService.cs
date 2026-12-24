using Damebooru.Core.DTOs;
using Damebooru.Core.Results;

namespace Damebooru.Processing.Services.AutoTagging;

public sealed class PostAutoTaggingService
{
    private readonly AutoTagScanService _scanService;
    private readonly AutoTagApplyService _applyService;
    private readonly PostReadService _postReadService;
    private readonly AutoTagConfigurationValidator _configurationValidator;

    public PostAutoTaggingService(
        AutoTagScanService scanService,
        AutoTagApplyService applyService,
        PostReadService postReadService,
        AutoTagConfigurationValidator configurationValidator)
    {
        _scanService = scanService;
        _applyService = applyService;
        _postReadService = postReadService;
        _configurationValidator = configurationValidator;
    }

    public async Task<Result<AutoTagPostResultDto>> AutoTagAsync(int postId, CancellationToken cancellationToken = default)
    {
        if (await _configurationValidator.ValidateAsync(cancellationToken) is Error configError)
        {
            return configError;
        }

        var scan = await _scanService.ScanPostAsync(postId, forceRefresh: true, cancellationToken);
        if (!scan.IsSuccess(out var scanResult, out var error))
        {
            return error;
        }

        var applyResult = AutoTagApplyResult.Empty;
        if (scanResult.ShouldApply)
        {
            var apply = await _applyService.ApplyScanAsync(postId, cancellationToken);
            if (!apply.IsSuccess(out applyResult, out error))
            {
                return error;
            }
        }

        if (await _postReadService.GetPostAsync(postId, cancellationToken) is not PostDto post)
        {
            return Error.NotFound("Post not found after auto-tagging.");
        }

        return new AutoTagPostResultDto
        {
            ScanStatus = scanResult.Status,
            AddedTags = applyResult.AddedTags,
            RemovedTags = applyResult.RemovedTags,
            UpdatedTagCategories = applyResult.UpdatedTagCategories,
            AddedSources = applyResult.AddedSources,
            Post = post
        };
    }
}
