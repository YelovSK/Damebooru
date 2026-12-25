using Damebooru.Core.Entities;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Tests;

public sealed class PostWriteServiceTagNormalizationTests
{
    [Fact]
    public async Task AddAndRemoveTagAsync_NormalizeManualTagInput()
    {
        await using var db = await CreateContextAsync();
        var post = await SeedPostAsync(db);
        var service = new PostWriteService(db);

        ResultAssert.Success(await service.AddTagAsync(post.Id, "  Artist:John_Doe  "));

        var tag = await db.Tags.SingleAsync();
        Assert.Equal("artist_john_doe", tag.Name);

        ResultAssert.Success(await service.RemoveTagAsync(post.Id, "ARTIST:JOHN_DOE"));

        Assert.Empty(await db.PostTags.ToListAsync());
    }

    [Fact]
    public async Task RemoveTag_DropsEverySource_AndAddingItBackRestoresThem()
    {
        await using var db = await CreateContextAsync();
        var post = await SeedPostAsync(db);
        var service = new PostWriteService(db);
        PostTagSource[] sources = [PostTagSource.Folder, PostTagSource.Ai];
        ResultAssert.Success(await service.AddTagAsync(post.Id, "fate/stay_night", sources));

        ResultAssert.Success(await service.RemoveTagAsync(post.Id, "fate/stay_night"));
        Assert.Empty(await db.PostTags.ToListAsync());

        ResultAssert.Success(await service.AddTagAsync(post.Id, "fate/stay_night", sources));
        Assert.Equal(sources, await db.PostTags.OrderBy(pt => pt.Source).Select(pt => pt.Source).ToArrayAsync());
    }

    [Fact]
    public async Task SetSources_ReplacesTheListInOrder()
    {
        await using var db = await CreateContextAsync();
        var post = await SeedPostAsync(db);
        var service = new PostWriteService(db);
        ResultAssert.Success(await service.SetSourcesAsync(post.Id, ["https://a", "https://b"]));

        ResultAssert.Success(await service.SetSourcesAsync(post.Id, ["https://b", " https://c ", "https://B", "https://a"]));

        Assert.Equal(["https://b", "https://c", "https://a"], await db.PostSources.OrderBy(s => s.Order).Select(s => s.Url).ToListAsync());
    }

    private static async Task<DamebooruDbContext> CreateContextAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<DamebooruDbContext>()
            .UseSqlite(connection)
            .Options;

        var context = new DamebooruDbContext(options);
        await context.Database.EnsureCreatedAsync();
        return context;
    }

    private static async Task<Post> SeedPostAsync(DamebooruDbContext db)
    {
        var post = new Post
        {
            ImportDate = new DateTime(2026, 5, 19, 12, 0, 0, DateTimeKind.Utc),
        };

        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post;
    }
}
