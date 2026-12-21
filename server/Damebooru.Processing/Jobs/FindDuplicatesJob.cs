using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Services.Duplicates;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Jobs;

public class FindDuplicatesJob : IScheduledJob
{
    public static readonly JobKey JobKey = JobKeys.FindDuplicates;
    public const string JobName = "Find Duplicates";

    internal sealed record DuplicatePostCandidate(int Id, string? PdqHash256, string ContentType);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<FindDuplicatesJob> _logger;

    public FindDuplicatesJob(IServiceScopeFactory scopeFactory, ILogger<FindDuplicatesJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public int DisplayOrder => 40;
    public JobKey Key => JobKey;
    public string Name => JobName;
    public string Description => "Scans for visually similar posts using PDQ hashes.";
    public bool SupportsAllMode => false;
    public string DefaultCron => "0 3 * * 0";

    public async Task<string> ExecuteAsync(JobContext context)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
        var settingsService = scope.ServiceProvider.GetRequiredService<DuplicateDetectionSettingsService>();
        var duplicateSettings = await settingsService.GetAsync(context.CancellationToken);

        context.Reporter.Report("Loading posts...");
        var posts = await db.Posts
            .AsNoTracking()
            .Select(p => new DuplicatePostCandidate(p.Id, p.PdqHash256, p.ContentType))
            .ToListAsync(context.CancellationToken);

        _logger.LogInformation("Loaded {Count} posts for duplicate analysis", posts.Count);

        context.Reporter.Report("Comparing PDQ hashes...");

        var pairs = FindSimilarPairs(
            posts,
            duplicateSettings.PerceptualSimilarityThresholdPercent,
            percent => context.Reporter.Report("Comparing PDQ hashes...", percent, 100),
            context.CancellationToken);

        context.Reporter.Report("Saving suggestions...");

        await using var transaction = await db.Database.BeginTransactionAsync(context.CancellationToken);
        await db.PostPairs
            .Where(p => p.Status == PostPairStatus.Suggested)
            .ExecuteDeleteAsync(context.CancellationToken);

        // Read only now, since posts may have been reviewed or removed while the hashes were being compared.
        var decidedPairs = (await db.PostPairs
                .Select(p => new { p.PostAId, p.PostBId })
                .ToListAsync(context.CancellationToken))
            .Select(p => (p.PostAId, p.PostBId))
            .ToHashSet();
        var variantGroupIds = await db.Posts
            .Select(p => new { p.Id, p.VariantGroupId })
            .ToDictionaryAsync(p => p.Id, p => p.VariantGroupId, context.CancellationToken);
        pairs.RemoveAll(pair => decidedPairs.Contains((pair.PostAId, pair.PostBId))
            || !variantGroupIds.TryGetValue(pair.PostAId, out var groupA)
            || !variantGroupIds.TryGetValue(pair.PostBId, out var groupB)
            || (groupA != null && groupA == groupB));

        db.PostPairs.AddRange(pairs);
        await db.SaveChangesAsync(context.CancellationToken);
        await transaction.CommitAsync(context.CancellationToken);

        var groups = SuggestedPairGroups.Build(pairs);
        var postCount = groups.Sum(g => g.PostIds.Count);
        _logger.LogInformation("Duplicate scan complete: {Groups} groups, {Posts} total posts", groups.Count, postCount);
        return $"Found {groups.Count} groups of similar posts ({postCount} posts).";
    }

    internal static List<PostPair> FindSimilarPairs(
        IReadOnlyCollection<DuplicatePostCandidate> posts,
        int similarityThresholdPercent,
        Action<int> reportPercent,
        CancellationToken cancellationToken)
    {
        var postIds = new List<int>();
        var hashList = new List<PdqHashWords>();
        foreach (var p in posts)
        {
            if (p.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(p.PdqHash256)
                && PdqHashMatchHelper.TryParseHex256(p.PdqHash256, out var words))
            {
                postIds.Add(p.Id);
                hashList.Add(words);
            }
        }

        var hashes = hashList.ToArray();
        var maxDistance = PdqHashMatchHelper.MaxDistance(similarityThresholdPercent);
        long totalComparisons = (long)hashes.Length * (hashes.Length - 1) / 2;
        long comparedSoFar = 0;
        var lastReportedPercent = -1;
        var progressLock = new object();

        return ParallelEnumerable.Range(0, hashes.Length)
            // Leaves a core for the web app and other jobs.
            .WithDegreeOfParallelism(Math.Max(1, Environment.ProcessorCount - 1))
            .WithCancellation(cancellationToken)
            .SelectMany(i =>
            {
                var matches = new List<PostPair>();
                for (int j = i + 1; j < hashes.Length; j++)
                {
                    var distance = PdqHashMatchHelper.Distance(hashes[i], hashes[j]);
                    if (distance <= maxDistance)
                    {
                        matches.Add(new PostPair
                        {
                            PostAId = Math.Min(postIds[i], postIds[j]),
                            PostBId = Math.Max(postIds[i], postIds[j]),
                            Status = PostPairStatus.Suggested,
                            SimilarityPercent = PdqHashMatchHelper.ToSimilarityPercent(distance),
                        });
                    }
                }

                lock (progressLock)
                {
                    comparedSoFar += hashes.Length - 1 - i;
                    var percent = (int)(comparedSoFar * 100 / Math.Max(1, totalComparisons));
                    if (percent != lastReportedPercent)
                    {
                        lastReportedPercent = percent;
                        reportPercent(percent);
                    }
                }

                return matches;
            })
            .ToList();
    }
}
