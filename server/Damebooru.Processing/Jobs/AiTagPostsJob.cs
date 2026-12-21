using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Extensions;
using Damebooru.Processing.Services.AiTagging;
using Damebooru.Processing.Services.AutoTagging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Jobs;

public sealed class AiTagPostsJob : IScheduledJob
{
    public static readonly JobKey JobKey = JobKeys.AiTagPosts;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AiTagPostsJob> _logger;

    public AiTagPostsJob(IServiceScopeFactory scopeFactory, ILogger<AiTagPostsJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public int DisplayOrder => 81;
    public JobKey Key => JobKey;
    public string Name => "AI Auto-Tag Posts";
    public string Description => "Runs the local AI tagging service for image posts and applies AI-owned tags.";
    public bool SupportsAllMode => true;
    public string DefaultCron => "15 */6 * * *";

    public async Task<string> ExecuteAsync(JobContext context)
    {
        using var scope = _scopeFactory.CreateScope();
        var config = scope.ServiceProvider.GetRequiredService<DamebooruConfig>();
        var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();

        if (!config.AiTagging.Enabled)
        {
            return "AI tagging is not enabled.";
        }

        var candidatePostIds = await GetCandidatePostIdsAsync(db, context.Mode, context.CancellationToken);
        var total = candidatePostIds.Count;
        if (total == 0)
        {
            return "No posts require AI tagging.";
        }

        var processed = 0;
        var completed = 0;
        var failed = 0;
        var tagsAdded = 0;
        var tagsRemoved = 0;
        var categoriesUpdated = 0;

        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, config.AiTagging.Parallelism),
            CancellationToken = context.CancellationToken,
        };
        // Only the tagger calls overlap. Two posts saving at once could both create the same new tag.
        using var saveLock = new SemaphoreSlim(1, 1);

        await Parallel.ForEachAsync(candidatePostIds, options, async (postId, ct) =>
        {
            using var postScope = _scopeFactory.CreateScope();
            var aiTaggingService = postScope.ServiceProvider.GetRequiredService<AiTaggingService>();

            try
            {
                var previewResult = await aiTaggingService.PreviewAsync(postId, ct);

                await saveLock.WaitAsync(ct);
                try
                {
                    if (previewResult.IsSuccess(out var preview, out var error)
                        && (await aiTaggingService.ApplyPreviewAsync(postId, preview, ct)).IsSuccess(out var applied, out error))
                    {
                        completed++;
                        tagsAdded += applied.AddedTags;
                        tagsRemoved += applied.RemovedTags;
                        categoriesUpdated += applied.UpdatedTagCategories;
                    }
                    else
                    {
                        Interlocked.Increment(ref failed);
                        _logger.LogWarning("AI tagging failed for post {PostId}: {Message}", postId, error.Message);
                    }
                }
                finally
                {
                    saveLock.Release();
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Interlocked.Increment(ref failed);
                _logger.LogWarning(ex, "AI tagging failed for post {PostId}", postId);
            }

            context.Reporter.Report("AI tagging posts...", Interlocked.Increment(ref processed), total);
        });

        return $"Completed {completed}, failed {failed}, added {tagsAdded} tags, removed {tagsRemoved} tags, updated {categoriesUpdated} categories.";
    }

    private static async Task<List<int>> GetCandidatePostIdsAsync(
        DamebooruDbContext db,
        JobMode mode,
        CancellationToken cancellationToken)
    {
        // Inbox posts only get predictions, so sorting doesn't carry AI tags into the library.
        var sortedPosts = await db.Posts
            .AsNoTracking()
            .WhereSortedAsync(db, cancellationToken);
        var imagePosts = sortedPosts
            .Where(p => EF.Functions.Like(p.ContentType, "image/%"));

        var candidatePostIds = mode == JobMode.All
            ? await imagePosts
                .OrderBy(p => p.Id)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken)
            : await imagePosts
                .Where(p => !p.PostTags.Any(pt => pt.Source == PostTagSource.Ai))
                .OrderBy(p => p.Id)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);

        return await AutoTagCandidateFilter.ExcludeAutoTagIgnoredPathsAsync(db, candidatePostIds, cancellationToken);
    }
}
