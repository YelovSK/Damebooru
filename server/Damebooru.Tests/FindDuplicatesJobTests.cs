using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Jobs;
using Damebooru.Processing.Services.Duplicates;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Damebooru.Tests;

public sealed class FindDuplicatesJobTests
{
    [Fact]
    public void BuildPerceptualGroups_ChainOfSimilarPairs_FormsOneGroupAtItsWeakestLink()
    {
        // 20 flipped bits between neighbours is 84% similar; A and C are 40 bits (69%) apart.
        var posts = new[]
        {
            Candidate(1, new string('0', 64)),
            Candidate(2, new string('f', 5) + new string('0', 59)),
            Candidate(3, new string('f', 10) + new string('0', 54)),
            Candidate(4, new string('f', 64)),
        };

        var groups = FindDuplicatesJob.BuildPerceptualGroups(
            posts,
            combinedSimilarityThresholdPercent: 80,
            DateTime.UtcNow,
            _ => { },
            CancellationToken.None);

        var group = Assert.Single(groups);
        Assert.Equal([1, 2, 3], group.Entries.Select(e => e.PostId));
        Assert.Equal(84, group.SimilarityPercent);
    }

    [Fact]
    public async Task ExecuteAsync_KeepAllDuringComparison_DoesNotRecreateGroup()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var services = await CreateServicesAsync(connection);
        var db = services.GetRequiredService<DamebooruDbContext>();
        var job = services.GetRequiredService<FindDuplicatesJob>();

        await job.ExecuteAsync(new JobContext
        {
            Reporter = new ComparisonReporter(() => db.DuplicateGroups.ExecuteUpdate(s => s.SetProperty(g => g.IsResolved, true)))
        });

        Assert.True((await db.DuplicateGroups.AsNoTracking().SingleAsync()).IsResolved);
    }

    [Fact]
    public async Task ExecuteAsync_CancelDuringComparison_PreservesPreviousQueue()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var services = await CreateServicesAsync(connection);
        var db = services.GetRequiredService<DamebooruDbContext>();
        var job = services.GetRequiredService<FindDuplicatesJob>();
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.ExecuteAsync(new JobContext
        {
            CancellationToken = cancellation.Token,
            Reporter = new ComparisonReporter(cancellation.Cancel)
        }));

        Assert.False((await db.DuplicateGroups.AsNoTracking().SingleAsync()).IsResolved);
        Assert.Equal(2, await db.DuplicateGroupEntries.CountAsync());
    }

    [Fact]
    public async Task ExecuteAsync_FailedReplacement_PreservesPreviousQueue()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var services = await CreateServicesAsync(connection);
        var db = services.GetRequiredService<DamebooruDbContext>();
        var job = services.GetRequiredService<FindDuplicatesJob>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_group BEFORE INSERT ON DuplicateGroups
            BEGIN SELECT RAISE(ABORT, 'save failed'); END;
            """);

        await Assert.ThrowsAsync<DbUpdateException>(() => job.ExecuteAsync(new JobContext()));

        var group = await db.DuplicateGroups.AsNoTracking().Include(g => g.Entries).SingleAsync();
        Assert.False(group.IsResolved);
        Assert.Equal(2, group.Entries.Count);
    }

    private sealed class ComparisonReporter(Action onComparison) : IJobReporter
    {
        public void Report(string activity, int? current = null, int? total = null)
        {
            if (current == 100)
            {
                onComparison();
            }
        }
    }

    private static async Task<ServiceProvider> CreateServicesAsync(SqliteConnection connection)
    {
        await connection.OpenAsync();
        var services = new ServiceCollection()
            .AddDbContext<DamebooruDbContext>(options => options.UseSqlite(connection))
            .AddScoped<DuplicateDetectionSettingsService>()
            .AddLogging()
            .AddTransient<FindDuplicatesJob>()
            .BuildServiceProvider();
        var db = services.GetRequiredService<DamebooruDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.DuplicateGroups.Add(new DuplicateGroup
        {
            Entries = new[] { "a", "b" }.Select(hash => new DuplicateGroupEntry
            {
                Post = new Post { ContentHash = hash, ContentType = "image/png", PdqHash256 = new string('0', 64) }
            }).ToList()
        });
        await db.SaveChangesAsync();
        return services;
    }

    private static FindDuplicatesJob.DuplicatePostCandidate Candidate(int id, string pdqHash) =>
        new(id, pdqHash, "image/png");
}
