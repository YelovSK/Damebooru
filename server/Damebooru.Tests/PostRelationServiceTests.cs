using Damebooru.Core.Entities;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Damebooru.Processing.Services.Duplicates;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Tests;

public class PostRelationServiceTests
{
    [Fact]
    public async Task MarkVariantsAsync_LinkingTwoGroups_MergesThem()
    {
        await using var db = await CreateContextAsync(postCount: 4);
        var service = new PostRelationService(db);
        ResultAssert.Success(await service.MarkVariantsAsync([1, 2]));
        ResultAssert.Success(await service.MarkVariantsAsync([3, 4]));

        ResultAssert.Success(await service.MarkVariantsAsync([2, 3]));

        Assert.Equal([1, 2, 3, 4], Assert.Single(await GetVariantGroupsAsync(db)));
    }

    [Fact]
    public async Task MarkVariantsAsync_ReplacesEarlierPairsWithinTheGroup()
    {
        await using var db = await CreateContextAsync(postCount: 3);
        await SuggestAsync(db, (1, 2), (2, 3));
        var service = new PostRelationService(db);
        ResultAssert.Success(await service.MarkNotRelatedAsync([1], [2]));

        ResultAssert.Success(await service.MarkVariantsAsync([1, 2]));

        Assert.Equal([(2, 3, PostPairStatus.Suggested)], await GetPairsAsync(db));
    }

    [Fact]
    public async Task MarkNotRelatedAsync_SeparatesPostFromTheRestOnly()
    {
        await using var db = await CreateContextAsync(postCount: 3);
        await SuggestAsync(db, (1, 2), (2, 3));

        ResultAssert.Success(await new PostRelationService(db).MarkNotRelatedAsync([3], [1, 2, 3]));

        Assert.Equal(
            [(1, 2, PostPairStatus.Suggested), (1, 3, PostPairStatus.NotRelated), (2, 3, PostPairStatus.NotRelated)],
            await GetPairsAsync(db));
    }

    [Fact]
    public async Task MarkNotRelatedAsync_KeepsExistingVariants()
    {
        await using var db = await CreateContextAsync(postCount: 3);
        var service = new PostRelationService(db);
        ResultAssert.Success(await service.MarkVariantsAsync([1, 2]));

        ResultAssert.Success(await service.MarkNotRelatedAsync([1, 2, 3], []));

        Assert.Equal([1, 2], Assert.Single(await GetVariantGroupsAsync(db)));
        Assert.Equal([(1, 3, PostPairStatus.NotRelated), (2, 3, PostPairStatus.NotRelated)], await GetPairsAsync(db));
    }

    [Fact]
    public async Task MarkNotRelatedAsync_AppliesToVariantsOfBothPosts()
    {
        await using var db = await CreateContextAsync(postCount: 4);
        var service = new PostRelationService(db);
        ResultAssert.Success(await service.MarkVariantsAsync([1, 2]));
        ResultAssert.Success(await service.MarkVariantsAsync([3, 4]));

        ResultAssert.Success(await service.MarkNotRelatedAsync([1], [3]));

        Assert.Equal(
            [
                (1, 3, PostPairStatus.NotRelated), (1, 4, PostPairStatus.NotRelated),
                (2, 3, PostPairStatus.NotRelated), (2, 4, PostPairStatus.NotRelated),
            ],
            await GetPairsAsync(db));
    }

    [Fact]
    public async Task ReturnVariantsToReviewAsync_SuggestsThePostAgainAndKeepsTheRest()
    {
        await using var db = await CreateContextAsync(postCount: 3);
        await db.Posts.Where(p => p.Id != 2).ExecuteUpdateAsync(s => s.SetProperty(p => p.PdqHash256, new string('0', 64)));
        var service = new PostRelationService(db);
        ResultAssert.Success(await service.MarkVariantsAsync([1, 2, 3]));

        ResultAssert.Success(await service.ReturnVariantsToReviewAsync([3]));

        Assert.Equal([1, 2], Assert.Single(await GetVariantGroupsAsync(db)));
        Assert.Equal([(1, 3, PostPairStatus.Suggested), (2, 3, PostPairStatus.Suggested)], await GetPairsAsync(db));
        Assert.Equal([100, null], await db.PostPairs.OrderBy(p => p.PostAId).Select(p => p.SimilarityPercent).ToListAsync());
    }

    [Fact]
    public async Task ReturnVariantsToReviewAsync_OneOfTwo_DeletesTheGroup()
    {
        await using var db = await CreateContextAsync(postCount: 2);
        var service = new PostRelationService(db);
        ResultAssert.Success(await service.MarkVariantsAsync([1, 2]));

        ResultAssert.Success(await service.ReturnVariantsToReviewAsync([1]));

        Assert.False(await db.VariantGroups.AnyAsync());
        Assert.False(await db.Posts.AnyAsync(p => p.VariantGroupId != null));
    }

    [Fact]
    public async Task ReturnNotRelatedToReviewAsync_UndoesTheDecisionAndKeepsVariants()
    {
        await using var db = await CreateContextAsync(postCount: 3);
        var service = new PostRelationService(db);
        ResultAssert.Success(await service.MarkVariantsAsync([1, 2]));
        ResultAssert.Success(await service.MarkNotRelatedAsync([1, 2], [3]));

        ResultAssert.Success(await service.ReturnNotRelatedToReviewAsync([1, 2], [3]));

        Assert.Equal([1, 2], Assert.Single(await GetVariantGroupsAsync(db)));
        Assert.Equal([(1, 3, PostPairStatus.Suggested), (2, 3, PostPairStatus.Suggested)], await GetPairsAsync(db));
    }

    [Fact]
    public async Task GetSuggestedGroupsAsync_ChainOfPairs_FormsOneGroupAtItsWeakestLink()
    {
        await using var db = await CreateContextAsync(postCount: 5);
        db.PostPairs.AddRange(
            new PostPair { PostAId = 1, PostBId = 2, SimilarityPercent = 95 },
            new PostPair { PostAId = 2, PostBId = 3, SimilarityPercent = 84 },
            new PostPair { PostAId = 4, PostBId = 5, SimilarityPercent = 90 });
        await db.SaveChangesAsync();

        var groups = await new DuplicateReadService(db).GetSuggestedGroupsAsync();

        Assert.Equal([90, 84], groups.Select(g => g.SimilarityPercent));
        Assert.Equal([1, 2, 3], groups[1].Posts.Select(p => p.Id).Order());
        Assert.Equal([(1, 2), (2, 3)], groups[1].SuggestedPairs.Select(p => (p.PostAId, p.PostBId)));
    }

    [Fact]
    public async Task GetRelatedPostsAsync_SplitsVariantsFromUndecidedSimilarPosts()
    {
        await using var db = await CreateContextAsync(postCount: 4);
        await db.Posts.ExecuteUpdateAsync(s => s.SetProperty(p => p.PdqHash256, new string('0', 64)));
        var service = new PostRelationService(db);
        ResultAssert.Success(await service.MarkVariantsAsync([1, 2]));
        ResultAssert.Success(await service.MarkNotRelatedAsync([3], [1]));

        var related = ResultAssert.Success(await new RelatedPostsService(db).GetRelatedPostsAsync(1));

        Assert.Equal([2], related.Variants.Select(p => p.Id));
        Assert.Equal([4], related.Similar.Select(p => p.Id));
    }

    [Fact]
    public async Task GetPostAsync_CountsVariantsWithoutThePostItself()
    {
        await using var db = await CreateContextAsync(postCount: 4);
        ResultAssert.Success(await new PostRelationService(db).MarkVariantsAsync([1, 2, 3]));
        var service = new PostReadService(db);

        Assert.Equal(2, ResultAssert.Success(await service.GetPostAsync(1, CancellationToken.None)).VariantCount);
        Assert.Equal(0, ResultAssert.Success(await service.GetPostAsync(4, CancellationToken.None)).VariantCount);
    }

    private static async Task<List<List<int>>> GetVariantGroupsAsync(DamebooruDbContext db)
        => await db.VariantGroups.AsNoTracking().Select(g => g.Posts.Select(p => p.Id).Order().ToList()).ToListAsync();

    private static async Task<List<(int, int, PostPairStatus)>> GetPairsAsync(DamebooruDbContext db)
        => (await db.PostPairs.AsNoTracking().OrderBy(p => p.PostAId).ThenBy(p => p.PostBId).ToListAsync())
            .Select(p => (p.PostAId, p.PostBId, p.Status))
            .ToList();

    private static async Task SuggestAsync(DamebooruDbContext db, params (int A, int B)[] pairs)
    {
        db.PostPairs.AddRange(pairs.Select(pair => new PostPair { PostAId = pair.A, PostBId = pair.B, SimilarityPercent = 90 }));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    private static async Task<DamebooruDbContext> CreateContextAsync(int postCount)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new DamebooruDbContext(new DbContextOptionsBuilder<DamebooruDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();

        db.Posts.AddRange(Enumerable.Range(1, postCount)
            .Select(id => new Post { Id = id, ContentHash = $"hash-{id}", ContentType = "image/png" }));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return db;
    }
}
