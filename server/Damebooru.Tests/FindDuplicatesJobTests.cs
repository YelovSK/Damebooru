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
    public void FindSimilarPairs_ReturnsOnlyPairsAboveThreshold()
    {
        // 20 flipped bits between neighbours is 84% similar; 1 and 3 are 40 bits (69%) apart.
        var posts = new[]
        {
            Candidate(2, new string('f', 5) + new string('0', 59)),
            Candidate(1, new string('0', 64)),
            Candidate(3, new string('f', 10) + new string('0', 54)),
            Candidate(4, new string('f', 64)),
        };

        var pairs = FindDuplicatesJob.FindSimilarPairs(posts, similarityThresholdPercent: 80, _ => { }, CancellationToken.None);

        Assert.Equal([(1, 2, 84), (2, 3, 84)], pairs.Select(p => (p.PostAId, p.PostBId, p.SimilarityPercent!.Value)).Order());
    }

    [Fact]
    public async Task ExecuteAsync_MarkedNotRelatedDuringComparison_IsNotSuggestedAgain()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var services = await CreateServicesAsync(connection);
        var db = services.GetRequiredService<DamebooruDbContext>();
        var job = services.GetRequiredService<FindDuplicatesJob>();

        ResultAssert.Success(await job.ExecuteAsync(new JobContext
        {
            Reporter = new ComparisonReporter(() => db.PostPairs.ExecuteUpdate(s => s.SetProperty(p => p.Status, PostPairStatus.NotRelated)))
        }));

        Assert.Equal(PostPairStatus.NotRelated, (await db.PostPairs.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task ExecuteAsync_Variants_AreNotSuggested()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var services = await CreateServicesAsync(connection);
        var db = services.GetRequiredService<DamebooruDbContext>();
        var postIds = await db.Posts.Select(p => p.Id).ToListAsync();
        ResultAssert.Success(await new PostRelationService(db).MarkVariantsAsync(postIds));

        ResultAssert.Success(await services.GetRequiredService<FindDuplicatesJob>().ExecuteAsync(new JobContext()));

        Assert.False(await db.PostPairs.AnyAsync());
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

        Assert.Equal(PostPairStatus.Suggested, (await db.PostPairs.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task ExecuteAsync_FailedReplacement_PreservesPreviousQueue()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var services = await CreateServicesAsync(connection);
        var db = services.GetRequiredService<DamebooruDbContext>();
        var job = services.GetRequiredService<FindDuplicatesJob>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_pair BEFORE INSERT ON PostPairs
            BEGIN SELECT RAISE(ABORT, 'save failed'); END;
            """);

        await Assert.ThrowsAsync<DbUpdateException>(() => job.ExecuteAsync(new JobContext()));

        Assert.Equal(PostPairStatus.Suggested, (await db.PostPairs.AsNoTracking().SingleAsync()).Status);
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
        var posts = new[] { "a", "b" }
            .Select(hash => new Post { ContentHash = hash, ContentType = "image/png", PdqHash256 = new byte[32] })
            .ToList();
        db.Posts.AddRange(posts);
        await db.SaveChangesAsync();
        db.PostPairs.Add(new PostPair { PostAId = posts[0].Id, PostBId = posts[1].Id, SimilarityPercent = 100 });
        await db.SaveChangesAsync();
        return services;
    }

    private static FindDuplicatesJob.DuplicatePostCandidate Candidate(int id, string pdqHash) =>
        new(id, Convert.FromHexString(pdqHash));
}
