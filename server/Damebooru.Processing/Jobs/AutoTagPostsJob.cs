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
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AutoTagPostsJob> _logger;

    public AutoTagPostsJob(IServiceScopeFactory scopeFactory, ILogger<AutoTagPostsJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public int DisplayOrder => 80;
    public JobKey Key => JobKey.Parse("auto-tag-posts");
    public string Name => "Auto-Tag Posts";
    public string Description => "Finds posts on Danbooru and Gelbooru and copies their tags, sources and rating. Running it for all posts also updates the tags of posts already found and searches again for the rest.";
    public bool SupportsAllMode => true;
    public string DefaultCron => "10 */6 * * *";

    public async Task<Result<string>> ExecuteAsync(JobContext context)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
        var configValidator = scope.ServiceProvider.GetRequiredService<AutoTagConfigurationValidator>();

        if (await configValidator.ValidateAsync(context.CancellationToken) is Error configError)
        {
            return configError;
        }

        var discoverySettingsService = scope.ServiceProvider.GetRequiredService<AutoTagDiscoverySettingsService>();
        var enabledProviders = await discoverySettingsService.GetEnabledDiscoveryProvidersAsync(context.CancellationToken);
        if (enabledProviders.Length == 0)
        {
            return "No auto-tag discovery sources are enabled.";
        }

        var refresh = context.Mode == JobMode.All;
        var postIds = await GetPostIdsAsync(db, refresh, enabledProviders, context.CancellationToken);
        if (postIds.Count == 0)
        {
            return "No posts require auto-tagging.";
        }

        var processed = 0;
        var matched = 0;
        var unmatched = 0;
        var postponed = 0;
        var failed = 0;
        var tagsAdded = 0;
        var tagsRemoved = 0;
        var sourcesAdded = 0;
        var unavailable = new Dictionary<AutoTagProvider, string>();

        foreach (var postId in postIds)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            using var postScope = _scopeFactory.CreateScope();
            var taggingService = postScope.ServiceProvider.GetRequiredService<BooruTaggingService>();

            try
            {
                var tagged = await taggingService.TagAsync(postId, refresh, unavailable.Keys.ToHashSet(), context.CancellationToken);
                if (!tagged.IsSuccess(out var result, out var error))
                {
                    failed++;
                    _logger.LogWarning("Auto-tagging failed for post {PostId}: {Message}", postId, error.Message);
                }
                else
                {
                    tagsAdded += result.AddedTags;
                    tagsRemoved += result.RemovedTags;
                    sourcesAdded += result.AddedSources;
                    if (result.Failure != null)
                    {
                        failed++;
                    }
                    else if (result.IsPostponed)
                    {
                        postponed++;
                    }
                    else if (result.HasMatch)
                    {
                        matched++;
                    }
                    else
                    {
                        unmatched++;
                    }

                    if (result.ProviderFailure is { StopCurrentRun: true } fatal)
                    {
                        unavailable[fatal.Provider] = fatal.Message;
                    }
                    else if (result.ProviderFailure is { RetryAfter: { } delay } limited && delay > TimeSpan.Zero)
                    {
                        context.Reporter.Report($"Waiting {delay.TotalSeconds:0}s for {limited.Provider} rate limit...", processed, postIds.Count);
                        await Task.Delay(delay, context.CancellationToken);
                    }
                }
            }
            catch (Exception ex) when (!context.CancellationToken.IsCancellationRequested)
            {
                failed++;
                _logger.LogWarning(ex, "Auto-tagging failed for post {PostId}", postId);
            }

            processed++;
            context.Reporter.Report("Auto-tagging posts...", processed, postIds.Count);
        }

        var summary = $"Matched {matched}, no match {unmatched}, failed {failed}, added {tagsAdded} tags, removed {tagsRemoved} tags, added {sourcesAdded} sources.";
        return unavailable.Count == 0
            ? summary
            : $"{summary} Stopped asking {string.Join(", ", unavailable.Select(provider => $"{provider.Key} ({provider.Value.TrimEnd('.')})"))}. Posts left waiting: {postponed}.";
    }

    private static async Task<List<int>> GetPostIdsAsync(
        DamebooruDbContext db,
        bool refresh,
        AutoTagProvider[] enabledProviders,
        CancellationToken cancellationToken)
    {
        var posts = await db.Posts
            .AsNoTracking()
            .AsSplitQuery()
            .OrderBy(p => p.Id)
            .Select(p => new
            {
                p.Id,
                p.ContentHash,
                Searches = p.BooruSearches.ToList(),
                Matches = p.BooruMatches.ToList(),
            })
            .ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var postIds = refresh
            // Daily limits and cancelled runs leave some posts out, so those left out for longest go first.
            ? posts
                .OrderBy(p => BooruTagPlan.LastRefreshed(p.ContentHash, p.Searches, p.Matches, enabledProviders))
                .Select(p => p.Id)
            : posts
                .Where(p => BooruTagPlan.Next(p.ContentHash, p.Searches, p.Matches, enabledProviders, now) != null)
                .Select(p => p.Id);

        return await AutoTagCandidateFilter.ExcludeAutoTagIgnoredPathsAsync(db, postIds.ToList(), cancellationToken);
    }
}
