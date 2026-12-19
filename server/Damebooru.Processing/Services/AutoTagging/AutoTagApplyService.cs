using Damebooru.Core.Entities;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services.AutoTagging;

public sealed class AutoTagApplyService
{
    private readonly DamebooruDbContext _db;

    public AutoTagApplyService(DamebooruDbContext db)
    {
        _db = db;
    }

    public async Task<Result<AutoTagApplyResult>> ApplyScanAsync(int postId, CancellationToken cancellationToken = default)
    {
        var scan = await _db.PostAutoTagScans
            .Include(s => s.Steps)
            .Include(s => s.Sources)
            .Include(s => s.Tags)
            .FirstOrDefaultAsync(s => s.PostId == postId, cancellationToken);
        if (scan == null)
        {
            return Error.NotFound($"No auto-tag scan exists for post {postId}.");
        }

        var post = await _db.Posts
            .Include(p => p.Sources)
            .Include(p => p.PostTags)
                .ThenInclude(pt => pt.Tag)
            .FirstOrDefaultAsync(p => p.Id == postId, cancellationToken);
        if (post == null)
        {
            return Error.NotFound($"Post {postId} was not found.");
        }

        var result = new MutableApplyResult();

        ApplySources(scan, post, result);
        await ApplyTagsAsync(scan, post, result, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        return new AutoTagApplyResult(result.AddedTags, result.RemovedTags, result.UpdatedTagCategories, result.AddedSources);
    }

    private static void ApplySources(PostAutoTagScan scan, Post post, MutableApplyResult result)
    {
        var existingUrls = post.Sources.Select(source => source.Url).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var url in scan.Sources.Select(source => source.Url))
        {
            if (existingUrls.Add(url))
            {
                post.Sources.Add(new PostSource
                {
                    Url = url,
                    Order = post.Sources.Count
                });
                result.AddedSources++;
            }
        }
    }

    private async Task ApplyTagsAsync(PostAutoTagScan scan, Post post, MutableApplyResult result, CancellationToken cancellationToken)
    {
        foreach (var provider in AutoTagDiscoveryPlan.MetadataProviders)
        {
            // Only a finished metadata step says what the provider's tags should be; after a failure, keep the current ones.
            var step = scan.Steps.FirstOrDefault(s => s.Provider == provider && s.Kind == AutoTagScanStepKind.Metadata);
            if (step?.Status is not (AutoTagScanStepStatus.Succeeded or AutoTagScanStepStatus.Skipped))
            {
                continue;
            }

            var tagSource = ToPostTagSource(provider);
            result.Add(await PostTagReconciler.ReconcileAsync(
                _db,
                post,
                tagSource,
                scan.Tags
                    .Where(tag => tag.Provider == provider)
                    .Select(tag => new PostTagReconciliationTarget(tag.Name, tag.Category)),
                cancellationToken));
            PostRatings.Apply(post, step.Rating, ToPostRatingSource(provider));
        }
    }

    private static PostRatingSource ToPostRatingSource(AutoTagProvider provider)
        => provider switch
        {
            AutoTagProvider.Danbooru => PostRatingSource.Danbooru,
            AutoTagProvider.Gelbooru => PostRatingSource.Gelbooru,
            _ => throw new InvalidOperationException($"Provider {provider} does not map to a rating source.")
        };

    private static PostTagSource ToPostTagSource(AutoTagProvider provider)
        => provider switch
        {
            AutoTagProvider.Danbooru => PostTagSource.Danbooru,
            AutoTagProvider.Gelbooru => PostTagSource.Gelbooru,
            _ => throw new InvalidOperationException($"Provider {provider} does not map to a post tag source.")
        };

    private sealed class MutableApplyResult
    {
        public int AddedTags { get; set; }
        public int RemovedTags { get; set; }
        public int UpdatedTagCategories { get; set; }
        public int AddedSources { get; set; }

        public void Add(PostTagReconciliationResult result)
        {
            AddedTags += result.AddedTags;
            RemovedTags += result.RemovedTags;
            UpdatedTagCategories += result.UpdatedTagCategories;
        }
    }
}
