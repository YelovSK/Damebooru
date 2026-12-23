using Damebooru.Core;
using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Services.AutoTagging;

public sealed class AutoTagScanService
{
    private sealed record PostScanTarget(int Id, string LibraryPath, string RelativePath, string ContentHash, string ContentType);

    private readonly DamebooruDbContext _db;
    private readonly IReadOnlyDictionary<AutoTagProvider, IExternalPostDiscoveryClient> _discoveryClients;
    private readonly IReadOnlyDictionary<AutoTagProvider, IExternalPostMetadataClient> _metadataClients;
    private readonly AutoTagDiscoverySettingsService _discoverySettingsService;
    private readonly IMediaFileProcessor _mediaFileProcessor;
    private readonly decimal _minimumSauceNaoSimilarity;
    private readonly ILogger<AutoTagScanService> _logger;

    public AutoTagScanService(
        DamebooruDbContext db,
        IEnumerable<IExternalPostDiscoveryClient> discoveryClients,
        IEnumerable<IExternalPostMetadataClient> metadataClients,
        AutoTagDiscoverySettingsService discoverySettingsService,
        IMediaFileProcessor mediaFileProcessor,
        DamebooruConfig config,
        ILogger<AutoTagScanService> logger)
    {
        _db = db;
        _discoveryClients = discoveryClients.ToDictionary(client => client.Provider);
        _metadataClients = metadataClients.ToDictionary(client => client.Provider);
        _discoverySettingsService = discoverySettingsService;
        _mediaFileProcessor = mediaFileProcessor;
        _minimumSauceNaoSimilarity = Math.Max(0m, config.ExternalApis.SauceNao.MinimumSimilarity);
        _logger = logger;
    }

    public Task<Result<AutoTagScanResult>> ScanPostAsync(int postId, CancellationToken cancellationToken = default)
        => ScanPostAsync(postId, forceRefresh: false, cancellationToken);

    public async Task<Result<AutoTagScanResult>> ScanPostAsync(int postId, bool forceRefresh, CancellationToken cancellationToken = default)
    {
        var post = await _db.PostFiles
            .AsNoTracking()
            .Where(f => f.PostId == postId)
            .OrderBy(f => f.Id)
            .Select(f => new PostScanTarget(f.PostId, f.Library.Path, f.RelativePath, f.Post.ContentHash, f.Post.ContentType))
            .FirstOrDefaultAsync(cancellationToken);
        if (post == null)
        {
            return Error.NotFound($"Post {postId} was not found.");
        }

        var isVideo = SupportedMedia.IsVideo(Path.GetExtension(post.RelativePath));

        var scan = await _db.PostAutoTagScans
            .Include(s => s.Steps)
            .Include(s => s.Candidates)
            .Include(s => s.Sources)
            .Include(s => s.Tags)
            .FirstOrDefaultAsync(s => s.PostId == postId, cancellationToken);

        if (scan == null)
        {
            scan = CreateScan(postId, post.ContentHash, _minimumSauceNaoSimilarity);
            _db.PostAutoTagScans.Add(scan);
        }
        else if (forceRefresh || scan.ContentHash != post.ContentHash
            || scan.SauceNaoMinimumSimilarity != _minimumSauceNaoSimilarity)
        {
            ResetScan(scan, post.ContentHash, _minimumSauceNaoSimilarity);
        }

        scan.Status = AutoTagScanStatus.InProgress;
        scan.LastStartedAtUtc = DateTime.UtcNow;
        scan.LastError = null;

        var discoverySettings = await _discoverySettingsService.GetAsync(cancellationToken);
        var enabledDiscoveryProviders = AutoTagDiscoverySettingsService.GetEnabledDiscoveryProviders(discoverySettings);
        if (isVideo)
        {
            enabledDiscoveryProviders = AutoTagDiscoveryPlan.OrderForVideo(enabledDiscoveryProviders);
        }

        var enabledDiscoveryProviderSet = enabledDiscoveryProviders.ToHashSet();

        RemoveDisabledDiscoveryCandidates(scan, enabledDiscoveryProviderSet);

        foreach (var provider in AutoTagDiscoveryPlan.OrderedDiscoveryProviders)
        {
            var step = EnsureStep(scan, provider, AutoTagScanStepKind.Discovery);
            if (!enabledDiscoveryProviderSet.Contains(provider))
            {
                MarkStepSkipped(step);
            }
        }

        foreach (var provider in AutoTagDiscoveryPlan.MetadataProviders)
        {
            EnsureStep(scan, provider, AutoTagScanStepKind.Metadata);
        }

        await _db.SaveChangesAsync(cancellationToken);

        var filePath = Path.Combine(post.LibraryPath, post.RelativePath);
        var md5Hash = await EnsureMd5HashAsync(scan, filePath, cancellationToken);
        var needsDiscovery = enabledDiscoveryProviders.Any(provider => ShouldRunStep(EnsureStep(scan, provider, AutoTagScanStepKind.Discovery)));
        var framePath = isVideo && needsDiscovery ? await TryExtractFrameAsync(post, filePath, cancellationToken) : null;
        bool discoveryComplete;
        AutoTagExecutionDirective? directive;
        try
        {
            var discoveryContext = new PostDiscoveryContext(
                post.Id,
                post.RelativePath,
                framePath == null ? post.ContentType : "image/png",
                framePath ?? filePath,
                md5Hash,
                discoverySettings.SauceNaoPrivacyMode);
            (discoveryComplete, directive) = await RunDiscoveryPipelineAsync(scan, discoveryContext, enabledDiscoveryProviders, cancellationToken);
        }
        finally
        {
            if (framePath != null)
            {
                File.Delete(framePath);
            }
        }

        if (discoveryComplete)
        {
            foreach (var provider in AutoTagDiscoveryPlan.MetadataProviders)
            {
                await RunMetadataStepAsync(scan, provider, isVideo, cancellationToken);
            }
        }

        scan.Status = CalculateOverallStatus(scan, enabledDiscoveryProviderSet);
        scan.LastCompletedAtUtc = DateTime.UtcNow;
        scan.LastError = scan.Status == AutoTagScanStatus.Completed
            ? null
            : string.Join(" | ", scan.Steps.Where(step => !string.IsNullOrWhiteSpace(step.LastError)).Select(step => $"{step.Provider}: {step.LastError}"));

        await _db.SaveChangesAsync(cancellationToken);
        var shouldApply = discoveryComplete && ShouldApply(scan, enabledDiscoveryProviders);
        return new AutoTagScanResult(scan.Status, shouldApply, directive);
    }

    /// <returns>The frame's temporary file, or null when the video can't be decoded. Its exact file can still be found by md5.</returns>
    private async Task<string?> TryExtractFrameAsync(PostScanTarget post, string videoPath, CancellationToken cancellationToken)
    {
        var framePath = Path.Combine(Path.GetTempPath(), $"damebooru-frame-{Guid.NewGuid():N}.png");
        try
        {
            await _mediaFileProcessor.ExtractRepresentativeFrameAsync(videoPath, framePath, cancellationToken);
            return framePath;
        }
        catch (Exception ex)
        {
            File.Delete(framePath);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            _logger.LogWarning(ex, "Failed to extract a frame of post {PostId} ({RelativePath}) for auto-tag discovery", post.Id, post.RelativePath);
            return null;
        }
    }

    private async Task<(bool Complete, AutoTagExecutionDirective? Directive)> RunDiscoveryPipelineAsync(
        PostAutoTagScan scan,
        PostDiscoveryContext context,
        IReadOnlyList<AutoTagProvider> enabledDiscoveryProviders,
        CancellationToken cancellationToken)
    {
        foreach (var provider in enabledDiscoveryProviders)
        {
            if (HasDiscoveryStoppingCandidate(scan))
            {
                MarkRemainingDiscoveryStepsSkipped(scan, provider, enabledDiscoveryProviders);
                return (true, null);
            }

            var step = EnsureStep(scan, provider, AutoTagScanStepKind.Discovery);
            if (!ShouldRunStep(step))
            {
                if (step.Status == AutoTagScanStepStatus.RetryableFailure)
                {
                    return (false, null);
                }

                continue;
            }

            if (scan.Candidates.Count > 0 && AutoTagDiscoveryPlan.IsReverseImageSearch(provider))
            {
                MarkStepSkipped(step);
                continue;
            }

            if (!_discoveryClients.TryGetValue(provider, out var client))
            {
                throw new InvalidOperationException($"No discovery client is registered for provider {provider}.");
            }

            PrepareStepAttempt(step);

            try
            {
                var result = await client.DiscoverAsync(context, cancellationToken);
                ReplaceProviderDiscoveryArtifacts(scan, provider, result);
                if (provider == AutoTagProvider.SauceNao)
                {
                    scan.SauceNaoPrivacyMode = context.SauceNaoPrivacyMode;
                }

                step.Status = AutoTagScanStepStatus.Succeeded;
                step.NextRetryAtUtc = null;
                step.LastError = null;

                if (AutoTagDiscoveryPlan.IsReverseImageSearch(provider) && scan.Candidates.Count > 0)
                {
                    MarkRemainingDiscoveryStepsSkipped(scan, provider, enabledDiscoveryProviders);
                    return (true, null);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(StackTraceWorthy(ex), "Auto-tag discovery failed for post {PostId} ({RelativePath}) at provider {Provider}: {Reason}", context.PostId, context.RelativePath, provider, ex.Message);
                var directive = HandleStepFailure(step, ex);

                // A retryable failure pauses discovery so the preferred provider gets another try first;
                // a permanent one will never succeed for this content, so fall through to the next provider.
                if (directive != null || step.Status == AutoTagScanStepStatus.RetryableFailure)
                {
                    return (false, directive);
                }
            }
        }

        return (true, null);
    }

    private static bool HasDiscoveryStoppingCandidate(PostAutoTagScan scan)
        => scan.Candidates.Any(candidate => AutoTagDiscoveryPlan.IsReverseImageSearch(candidate.DiscoveryProvider));

    private async Task RunMetadataStepAsync(PostAutoTagScan scan, AutoTagProvider provider, bool isVideo, CancellationToken cancellationToken)
    {
        var step = EnsureStep(scan, provider, AutoTagScanStepKind.Metadata);
        var candidate = scan.Candidates
            .Where(c => c.Provider == provider)
            .OrderByDescending(c => c.Similarity)
            .FirstOrDefault();

        if (candidate == null)
        {
            step.Status = AutoTagScanStepStatus.Skipped;
            step.ExternalPostId = null;
            step.NextRetryAtUtc = null;
            step.LastError = null;
            RemoveProviderMetadata(scan, provider);
            return;
        }

        var candidateChanged = step.ExternalPostId != candidate.ExternalPostId;
        if (!candidateChanged && !ShouldRunStep(step))
        {
            return;
        }

        if (!_metadataClients.TryGetValue(provider, out var client))
        {
            throw new InvalidOperationException($"No metadata client is registered for provider {provider}.");
        }

        if (candidateChanged)
        {
            RemoveProviderMetadata(scan, provider);
        }

        PrepareStepAttempt(step);
        step.ExternalPostId = candidate.ExternalPostId;

        try
        {
            var details = await client.GetPostDetailsAsync(candidate.ExternalPostId, cancellationToken);
            if (details == null)
            {
                step.Status = AutoTagScanStepStatus.Skipped;
                step.NextRetryAtUtc = null;
                step.LastError = null;
                RemoveProviderMetadata(scan, provider);
                return;
            }

            ReplaceProviderSources(scan, provider, details.SourceUrls.Append(details.CanonicalUrl));
            ReplaceProviderTags(scan, provider, details.PostId, details.Tags);
            step.Rating = details.Rating;
            // One frame of a video can match a still image, which is never a better copy of the video.
            SetFile(step, isVideo && !IsVideoFile(details.File) ? null : details.File);

            step.Status = AutoTagScanStepStatus.Succeeded;
            step.NextRetryAtUtc = null;
            step.LastError = null;
            step.ExternalPostId = details.PostId;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(StackTraceWorthy(ex), "Auto-tag metadata scan failed for post {PostId} at provider {Provider}: {Reason}", scan.PostId, provider, ex.Message);
            HandleStepFailure(step, ex);
        }
    }

    private static PostAutoTagScan CreateScan(int postId, string contentHash, decimal minimumSauceNaoSimilarity)
        => new()
        {
            PostId = postId,
            ContentHash = contentHash,
            SauceNaoMinimumSimilarity = minimumSauceNaoSimilarity,
            Status = AutoTagScanStatus.Pending
        };

    private static void ResetScan(PostAutoTagScan scan, string contentHash, decimal minimumSauceNaoSimilarity)
    {
        if (scan.ContentHash != contentHash)
        {
            scan.ContentHash = contentHash;
            scan.Md5Hash = null;
        }

        scan.SauceNaoMinimumSimilarity = minimumSauceNaoSimilarity;
        scan.SauceNaoPrivacyMode = false;
        scan.Status = AutoTagScanStatus.Pending;
        scan.LastCompletedAtUtc = null;
        scan.LastError = null;
        scan.Candidates.Clear();
        scan.Sources.Clear();
        scan.Tags.Clear();
        foreach (var step in scan.Steps)
        {
            step.Status = AutoTagScanStepStatus.Pending;
            step.AttemptCount = 0;
            step.LastAttemptAtUtc = null;
            step.NextRetryAtUtc = null;
            step.LastError = null;
            step.ExternalPostId = null;
            step.Rating = null;
            SetFile(step, null);
        }
    }

    private static void SetFile(PostAutoTagScanStep step, ExternalPostFile? file)
    {
        step.FileWidth = file?.Width;
        step.FileHeight = file?.Height;
        step.FileSizeBytes = file?.SizeBytes;
    }

    private static PostAutoTagScanStep EnsureStep(PostAutoTagScan scan, AutoTagProvider provider, AutoTagScanStepKind kind)
    {
        var step = scan.Steps.FirstOrDefault(s => s.Provider == provider && s.Kind == kind);
        if (step != null)
        {
            return step;
        }

        step = new PostAutoTagScanStep { Provider = provider, Kind = kind };
        scan.Steps.Add(step);
        return step;
    }

    // Permanent failures stay failed until the content changes or a forced refresh resets the scan.
    private static bool ShouldRunStep(PostAutoTagScanStep step)
        => step.Status == AutoTagScanStepStatus.Pending
           || (step.Status == AutoTagScanStepStatus.RetryableFailure && (step.NextRetryAtUtc == null || step.NextRetryAtUtc <= DateTime.UtcNow));

    private static void PrepareStepAttempt(PostAutoTagScanStep step)
    {
        step.AttemptCount++;
        step.LastAttemptAtUtc = DateTime.UtcNow;
        step.Status = AutoTagScanStepStatus.Running;
        step.LastError = null;
    }

    // A provider refusing a request is expected, so its stack trace says nothing; the message carries what the provider said.
    private static Exception? StackTraceWorthy(Exception exception)
        => exception is ExternalProviderException ? null : exception;

    private static AutoTagExecutionDirective? HandleStepFailure(PostAutoTagScanStep step, Exception exception)
    {
        // Only the provider rejecting the image itself is permanent; outages, odd responses and our own bugs get retried.
        var providerException = exception as ExternalProviderException;
        var isRetryable = providerException?.RejectsImage != true;

        step.Status = isRetryable
            ? AutoTagScanStepStatus.RetryableFailure
            : AutoTagScanStepStatus.PermanentFailure;
        step.LastError = exception.Message;
        step.NextRetryAtUtc = isRetryable
            ? DateTime.UtcNow.Add(providerException?.RetryAfter ?? TimeSpan.FromMinutes(Math.Min(60, Math.Max(1, step.AttemptCount * 5))))
            : null;

        return providerException == null || (!providerException.StopCurrentRun && providerException.RetryAfter == null)
            ? null
            : new AutoTagExecutionDirective(providerException.Provider, providerException.Message, providerException.RetryAfter, providerException.StopCurrentRun);
    }

    private static bool IsVideoFile(ExternalPostFile? file)
        => Uri.TryCreate(file?.Url, UriKind.Absolute, out var uri) && SupportedMedia.IsVideo(Path.GetExtension(uri.AbsolutePath));

    private void ReplaceProviderDiscoveryArtifacts(PostAutoTagScan scan, AutoTagProvider discoveryProvider, ExternalDiscoveryResult result)
    {
        ReplaceProviderSources(scan, discoveryProvider, result.Matches.Select(match => match.Url));

        foreach (var existingCandidate in scan.Candidates.Where(candidate => candidate.DiscoveryProvider == discoveryProvider).ToList())
        {
            scan.Candidates.Remove(existingCandidate);
        }

        var metadataReferences = result.Matches
            .SelectMany(match => _metadataClients.Values
                .Select(client => client.TryParseReference(match.Url, match.Score))
                .Where(reference => reference != null)
                .Select(reference => reference!))
            .GroupBy(reference => (reference.Provider, reference.ExternalPostId), reference => reference)
            .Select(group => group.OrderByDescending(reference => reference.Score).First())
            .ToList();

        foreach (var candidate in metadataReferences)
        {
            scan.Candidates.Add(new PostAutoTagScanCandidate
            {
                DiscoveryProvider = discoveryProvider,
                Provider = candidate.Provider,
                ExternalPostId = candidate.ExternalPostId,
                Similarity = candidate.Score,
                CanonicalUrl = candidate.CanonicalUrl
            });
        }
    }

    private static void MarkRemainingDiscoveryStepsSkipped(
        PostAutoTagScan scan,
        AutoTagProvider lastAttemptedProvider,
        IReadOnlyList<AutoTagProvider> enabledDiscoveryProviders)
    {
        var seenProvider = false;
        foreach (var provider in enabledDiscoveryProviders)
        {
            if (provider == lastAttemptedProvider)
            {
                seenProvider = true;
                continue;
            }

            if (!seenProvider)
            {
                continue;
            }

            var step = EnsureStep(scan, provider, AutoTagScanStepKind.Discovery);
            if (step.Status == AutoTagScanStepStatus.Pending)
            {
                MarkStepSkipped(step);
            }
        }
    }

    private static void RemoveDisabledDiscoveryCandidates(PostAutoTagScan scan, IReadOnlySet<AutoTagProvider> enabledDiscoveryProviders)
    {
        foreach (var candidate in scan.Candidates.Where(candidate => !enabledDiscoveryProviders.Contains(candidate.DiscoveryProvider)).ToList())
        {
            scan.Candidates.Remove(candidate);
        }
    }

    private static void MarkStepSkipped(PostAutoTagScanStep step)
    {
        step.Status = AutoTagScanStepStatus.Skipped;
        step.NextRetryAtUtc = null;
        step.LastError = null;
    }

    private async Task<string> EnsureMd5HashAsync(PostAutoTagScan scan, string filePath, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(scan.Md5Hash))
        {
            return scan.Md5Hash;
        }

        await using var stream = File.OpenRead(filePath);
        using var md5 = MD5.Create();
        var hash = await md5.ComputeHashAsync(stream, cancellationToken);
        scan.Md5Hash = Convert.ToHexStringLower(hash);
        await _db.SaveChangesAsync(cancellationToken);
        return scan.Md5Hash;
    }

    private static void ReplaceProviderSources(PostAutoTagScan scan, AutoTagProvider provider, IEnumerable<string> urls)
    {
        foreach (var existing in scan.Sources.Where(source => source.Provider == provider).ToList())
        {
            scan.Sources.Remove(existing);
        }

        foreach (var url in urls.Select(url => url.Trim()).Where(url => !string.IsNullOrWhiteSpace(url)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            scan.Sources.Add(new PostAutoTagScanSource
            {
                Provider = provider,
                Url = url
            });
        }
    }

    private static void ReplaceProviderTags(PostAutoTagScan scan, AutoTagProvider provider, long externalPostId, IEnumerable<ExternalTagData> tags)
    {
        foreach (var existing in scan.Tags.Where(tag => tag.Provider == provider).ToList())
        {
            scan.Tags.Remove(existing);
        }

        foreach (var group in tags
                     .Select(tag => new ExternalTagData(Tag.NormalizeName(tag.Name), tag.Category))
                     .Where(tag => !string.IsNullOrWhiteSpace(tag.Name))
                     .GroupBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase))
        {
            scan.Tags.Add(new PostAutoTagScanTag
            {
                Provider = provider,
                ExternalPostId = externalPostId,
                Name = group.Key,
                Category = PickPreferredCategory(group.Select(tag => tag.Category))
            });
        }
    }

    private static void RemoveProviderMetadata(PostAutoTagScan scan, AutoTagProvider provider)
    {
        foreach (var step in scan.Steps.Where(step => step.Provider == provider && step.Kind == AutoTagScanStepKind.Metadata))
        {
            step.Rating = null;
            SetFile(step, null);
        }

        foreach (var existingSource in scan.Sources.Where(source => source.Provider == provider).ToList())
        {
            scan.Sources.Remove(existingSource);
        }

        foreach (var existingTag in scan.Tags.Where(tag => tag.Provider == provider).ToList())
        {
            scan.Tags.Remove(existingTag);
        }
    }

    private static TagCategoryKind PickPreferredCategory(IEnumerable<TagCategoryKind> categories)
    {
        foreach (var category in categories)
        {
            if (category != TagCategoryKind.General)
            {
                return category;
            }
        }

        return TagCategoryKind.General;
    }

    private static AutoTagScanStatus CalculateOverallStatus(PostAutoTagScan scan, IReadOnlySet<AutoTagProvider> enabledDiscoveryProviders)
    {
        var relevantSteps = scan.Steps
            .Where(step => step.Kind == AutoTagScanStepKind.Metadata
                || (step.Kind == AutoTagScanStepKind.Discovery && enabledDiscoveryProviders.Contains(step.Provider)))
            .ToList();

        if (relevantSteps.Count == 0)
        {
            return AutoTagScanStatus.Completed;
        }

        var hasRetryableFailure = relevantSteps.Any(step => step.Status == AutoTagScanStepStatus.RetryableFailure);
        var hasPermanentFailure = relevantSteps.Any(step => step.Status == AutoTagScanStepStatus.PermanentFailure);
        var hasSuccessOrSkip = relevantSteps.Any(step => step.Status is AutoTagScanStepStatus.Succeeded or AutoTagScanStepStatus.Skipped);

        if (!hasRetryableFailure && !hasPermanentFailure && relevantSteps.All(step => step.Status is AutoTagScanStepStatus.Succeeded or AutoTagScanStepStatus.Skipped))
        {
            return AutoTagScanStatus.Completed;
        }

        if (hasSuccessOrSkip)
        {
            return AutoTagScanStatus.Partial;
        }

        return AutoTagScanStatus.Failed;
    }

    private static bool ShouldApply(PostAutoTagScan scan, IReadOnlyList<AutoTagProvider> enabledDiscoveryProviders)
        => enabledDiscoveryProviders.Count > 0
           && scan.Steps.Any(step => (step.Kind == AutoTagScanStepKind.Metadata
                   || (step.Kind == AutoTagScanStepKind.Discovery && enabledDiscoveryProviders.Contains(step.Provider)))
               && step.Status is AutoTagScanStepStatus.Succeeded or AutoTagScanStepStatus.Skipped);
}
