using Damebooru.Core;
using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Services.AutoTagging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Jobs;

public sealed class AutoTagPostsJob : IScheduledJob
{
    public static readonly JobKey JobKey = JobKeys.AutoTagPosts;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AutoTagPostsJob> _logger;

    public AutoTagPostsJob(IServiceScopeFactory scopeFactory, ILogger<AutoTagPostsJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public int DisplayOrder => 80;
    public JobKey Key => JobKey;
    public string Name => "Auto-Tag Posts";
    public string Description => "Runs external auto-tag scans for posts and applies provider-owned tags and source URLs.";
    public bool SupportsAllMode => true;
    public string DefaultCron => "10 */6 * * *";

    public async Task<string> ExecuteAsync(JobContext context)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
        var configValidator = scope.ServiceProvider.GetRequiredService<AutoTagConfigurationValidator>();

        if (await configValidator.ValidateAsync(context.CancellationToken) is Error configError)
        {
            throw new InvalidOperationException(configError.Message);
        }

        var discoverySettingsService = scope.ServiceProvider.GetRequiredService<AutoTagDiscoverySettingsService>();
        var enabledDiscoveryProviders = await discoverySettingsService.GetEnabledDiscoveryProvidersAsync(context.CancellationToken);
        if (enabledDiscoveryProviders.Length == 0)
        {
            return "No auto-tag discovery sources are enabled.";
        }

        var candidatePostIds = await GetCandidatePostIdsAsync(db, context.Mode, enabledDiscoveryProviders, context.CancellationToken);
        var total = candidatePostIds.Count;
        if (total == 0)
        {
            return "No posts require auto-tagging.";
        }

        var processed = 0;
        var completed = 0;
        var partial = 0;
        var failed = 0;
        var tagsAdded = 0;
        var tagsRemoved = 0;
        var sourcesAdded = 0;
        string? earlyStopReason = null;

        foreach (var postId in candidatePostIds)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            using var postScope = _scopeFactory.CreateScope();
            var scanService = postScope.ServiceProvider.GetRequiredService<AutoTagScanService>();
            var applyService = postScope.ServiceProvider.GetRequiredService<AutoTagApplyService>();

            try
            {
                var result = await ScanAndApplyAsync(scanService, applyService, postId, context.CancellationToken);
                if (!result.IsSuccess(out var run, out var error))
                {
                    failed++;
                    _logger.LogWarning("Auto-tagging failed for post {PostId}: {Message}", postId, error.Message);
                }
                else
                {
                    var (scanResult, applyResult) = run;
                    tagsAdded += applyResult.AddedTags;
                    tagsRemoved += applyResult.RemovedTags;
                    sourcesAdded += applyResult.AddedSources;

                    if (scanResult.Status == AutoTagScanStatus.Completed)
                    {
                        completed++;
                    }
                    else if (scanResult.Status == AutoTagScanStatus.Partial)
                    {
                        partial++;
                    }
                    else
                    {
                        failed++;
                    }

                    if (scanResult.Directive != null)
                    {
                        if (scanResult.Directive.Delay is { } delay && delay > TimeSpan.Zero && !scanResult.Directive.StopCurrentRun)
                        {
                            context.Reporter.Report($"Waiting {delay.TotalSeconds:0}s for {scanResult.Directive.Provider} rate limit...", processed, total);
                            await Task.Delay(delay, context.CancellationToken);
                        }

                        if (scanResult.Directive.StopCurrentRun)
                        {
                            earlyStopReason = scanResult.Directive.Reason;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogWarning(ex, "Auto-tagging failed for post {PostId}", postId);
            }

            processed++;
            context.Reporter.Report("Auto-tagging posts...", processed, total);

            if (earlyStopReason != null)
            {
                break;
            }
        }

        return earlyStopReason == null
            ? $"Completed {completed}, partial {partial}, failed {failed}, added {tagsAdded} tags, removed {tagsRemoved} tags, added {sourcesAdded} sources."
            : $"Stopped early: {earlyStopReason.TrimEnd('.')}. Processed {processed}/{total},completed {completed}, partial {partial}, failed {failed}, added {tagsAdded} tags, removed {tagsRemoved} tags, added {sourcesAdded} sources.";
    }

    private sealed record ScanAndApplyResult(AutoTagScanResult Scan, AutoTagApplyResult Apply);

    private static async Task<Result<ScanAndApplyResult>> ScanAndApplyAsync(
        AutoTagScanService scanService,
        AutoTagApplyService applyService,
        int postId,
        CancellationToken cancellationToken)
    {
        var scanResult = await scanService.ScanPostAsync(postId, cancellationToken);
        if (!scanResult.IsSuccess(out var scan, out var error))
        {
            return error;
        }

        if (!scan.ShouldApply)
        {
            return new ScanAndApplyResult(scan, AutoTagApplyResult.Empty);
        }

        return await applyService.ApplyScanAsync(postId, cancellationToken) switch
        {
            AutoTagApplyResult apply => new ScanAndApplyResult(scan, apply),
            Error applyError => applyError
        };
    }

    private static async Task<List<int>> GetCandidatePostIdsAsync(
        DamebooruDbContext db,
        JobMode mode,
        IReadOnlyCollection<AutoTagProvider> currentDiscoveryProviders,
        CancellationToken cancellationToken)
    {
        var currentDiscoveryProviderArray = currentDiscoveryProviders.ToArray();
        var imagePosts = db.Posts
            .AsNoTracking()
            .Where(p => EF.Functions.Like(p.ContentType, "image/%"));

        if (mode == JobMode.All)
        {
            var allPostIds = await imagePosts
                .OrderBy(p => p.Id)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);

            return await AutoTagCandidateFilter.ExcludeAutoTagIgnoredPathsAsync(db, allPostIds, cancellationToken);
        }

        var now = DateTime.UtcNow;
        var missingPostIds = await imagePosts
            .GroupJoin(
                db.PostAutoTagScans.AsNoTracking(),
                post => post.Id,
                scan => scan.PostId,
                (post, scans) => new { Post = post, Scan = scans.FirstOrDefault() })
            .Where(x => x.Scan == null
                || x.Scan.ContentHash != x.Post.ContentHash
                || x.Scan.Status == AutoTagScanStatus.Pending
                || x.Scan.Status == AutoTagScanStatus.InProgress
                || (x.Scan.Status == AutoTagScanStatus.Partial
                    && db.PostAutoTagScanSteps.Any(step => step.ScanId == x.Scan.Id
                        && (step.Status == AutoTagScanStepStatus.Pending
                            || step.Status == AutoTagScanStepStatus.Running
                            || (step.Status == AutoTagScanStepStatus.RetryableFailure && step.NextRetryAtUtc <= now))))
                || (x.Scan.Status == AutoTagScanStatus.Completed
                    && !db.PostAutoTagScanCandidates.Any(candidate => candidate.ScanId == x.Scan.Id)
                    && db.PostAutoTagScanSteps.Count(step => step.ScanId == x.Scan.Id
                        && step.Kind == AutoTagScanStepKind.Discovery
                        && currentDiscoveryProviderArray.Contains(step.Provider)) < currentDiscoveryProviderArray.Length)
                || db.PostAutoTagScanSteps.Any(step => step.ScanId == x.Scan!.Id && step.Status == AutoTagScanStepStatus.RetryableFailure && step.NextRetryAtUtc <= now))
            .OrderBy(x => x.Post.Id)
            .Select(x => x.Post.Id)
            .ToListAsync(cancellationToken);

        return await AutoTagCandidateFilter.ExcludeAutoTagIgnoredPathsAsync(db, missingPostIds, cancellationToken);
    }
}
