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

        context.Reporter.Report("Clearing old unresolved groups...");
        await db.DuplicateGroups
            .Where(g => !g.IsResolved)
            .ExecuteDeleteAsync(context.CancellationToken);

        context.Reporter.Report("Loading resolved groups...");
        var resolvedGroups = await db.DuplicateGroups
            .Where(g => g.IsResolved)
            .Include(g => g.Entries)
            .ToListAsync(context.CancellationToken);
        var resolvedGroupSignatures = resolvedGroups
            .Select(group => string.Join(",", group.Entries.Select(e => e.PostId).OrderBy(id => id)))
            .ToHashSet();

        context.Reporter.Report("Comparing PDQ hashes...");

        var newGroups = BuildPerceptualGroups(
            posts,
            resolvedGroupSignatures,
            duplicateSettings.PerceptualSimilarityThresholdPercent,
            DateTime.UtcNow,
            percent => context.Reporter.Report("Comparing PDQ hashes...", percent, 100),
            context.CancellationToken);

        _logger.LogInformation("Found {Count} perceptual duplicate groups", newGroups.Count);

        context.Reporter.Report("Saving duplicate groups...");

        if (newGroups.Count > 0)
        {
            db.DuplicateGroups.AddRange(newGroups);
            await db.SaveChangesAsync(context.CancellationToken);
        }

        var totalEntries = newGroups.Sum(g => g.Entries.Count);
        _logger.LogInformation("Duplicate scan complete: {Groups} groups, {Entries} total posts", newGroups.Count, totalEntries);
        return $"Found {newGroups.Count} duplicate groups ({totalEntries} posts).";
    }

    internal static List<DuplicateGroup> BuildPerceptualGroups(
        IReadOnlyCollection<DuplicatePostCandidate> posts,
        ISet<string> resolvedGroupSignatures,
        int combinedSimilarityThresholdPercent,
        DateTime detectedAtUtc,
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
        var maxDistance = PdqHashMatchHelper.MaxDistance(combinedSimilarityThresholdPercent);
        long totalComparisons = (long)hashes.Length * (hashes.Length - 1) / 2;
        long comparedSoFar = 0;
        var lastReportedPercent = -1;
        var progressLock = new object();

        var pairs = ParallelEnumerable.Range(0, hashes.Length)
            // Leaves a core for the web app and other jobs.
            .WithDegreeOfParallelism(Math.Max(1, Environment.ProcessorCount - 1))
            .WithCancellation(cancellationToken)
            .SelectMany(i =>
            {
                var matches = new List<(int A, int B, int Similarity)>();
                for (int j = i + 1; j < hashes.Length; j++)
                {
                    var distance = PdqHashMatchHelper.Distance(hashes[i], hashes[j]);
                    if (distance <= maxDistance)
                    {
                        matches.Add((i, j, PdqHashMatchHelper.ToSimilarityPercent(distance)));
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

        var parent = Enumerable.Range(0, hashes.Length).ToArray();
        foreach (var (a, b, _) in pairs)
        {
            parent[FindRoot(parent, a)] = FindRoot(parent, b);
        }

        // A group spans whole chains of similar pairs, so it is only as similar as its weakest pair.
        var weakestSimilarityByRoot = new Dictionary<int, int>();
        foreach (var (index, _, similarity) in pairs)
        {
            var root = FindRoot(parent, index);
            weakestSimilarityByRoot[root] = Math.Min(similarity, weakestSimilarityByRoot.GetValueOrDefault(root, similarity));
        }

        var groups = new List<DuplicateGroup>();
        foreach (var component in Enumerable.Range(0, hashes.Length).GroupBy(index => FindRoot(parent, index)))
        {
            if (!weakestSimilarityByRoot.TryGetValue(component.Key, out var groupSimilarity))
            {
                continue;
            }

            var groupPostIds = component.Select(index => postIds[index]).Order().ToList();
            if (resolvedGroupSignatures.Contains(string.Join(",", groupPostIds)))
            {
                continue;
            }

            groups.Add(new DuplicateGroup
            {
                SimilarityPercent = groupSimilarity,
                DetectedDate = detectedAtUtc,
                Entries = groupPostIds.Select(id => new DuplicateGroupEntry { PostId = id }).ToList()
            });
        }

        return groups;
    }

    private static int FindRoot(int[] parent, int index)
    {
        while (parent[index] != index)
        {
            parent[index] = parent[parent[index]];
            index = parent[index];
        }

        return index;
    }
}
