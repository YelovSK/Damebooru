using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Tests;

public class LibraryServiceTests
{
    [Fact]
    public async Task AddIgnoredPathAsync_PreservesPostWithOtherFiles_AndReconcilesFolderTags()
    {
        await using var testDb = await TestDb.CreateAsync();
        var db = testDb.Context;

        var libA = new Library { Name = "LibA", Path = "/lib-a" };
        var libB = new Library { Name = "LibB", Path = "/lib-b" };
        db.Libraries.AddRange(libA, libB);
        await db.SaveChangesAsync();

        var ignoredOnly = CreatePost("hash-ignored-only", (libA.Id, "ignored/a.png"));
        var shared = CreatePost("hash-shared", (libA.Id, "ignored/b.png"), (libB.Id, "kept/b.png"));
        db.Posts.AddRange(ignoredOnly, shared);
        await db.SaveChangesAsync();

        var folderTagging = new FolderTaggingService();
        await folderTagging.SyncPostFolderTagsAsync(db, [ignoredOnly.Id, shared.Id]);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new LibraryService(db, jobService: null!, scopeFactory: null!, folderTagging);
        var result = await service.AddIgnoredPathAsync(libA.Id, new AddLibraryIgnoredPathDto { Path = "ignored" });

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(1, result.Value!.RemovedPostCount);

        Assert.False(await db.Posts.AnyAsync(p => p.Id == ignoredOnly.Id));
        Assert.True(await db.Posts.AnyAsync(p => p.Id == shared.Id));

        var remainingFiles = await db.PostFiles
            .AsNoTracking()
            .Where(pf => pf.PostId == shared.Id)
            .Select(pf => new { pf.LibraryId, pf.RelativePath })
            .ToListAsync();
        var remainingFile = Assert.Single(remainingFiles);
        Assert.Equal(libB.Id, remainingFile.LibraryId);
        Assert.Equal("kept/b.png", remainingFile.RelativePath);

        var folderTags = await db.PostTags
            .AsNoTracking()
            .Where(pt => pt.PostId == shared.Id && pt.Source == PostTagSource.Folder)
            .Select(pt => pt.Tag.Name)
            .ToListAsync();
        Assert.Equal(["kept"], folderTags);
    }

    [Fact]
    public async Task DeleteLibraryAsync_DeletesEmptyPosts_AndReconcilesSurvivingFolderTags()
    {
        await using var testDb = await TestDb.CreateAsync();
        var db = testDb.Context;

        var libA = new Library { Name = "LibA", Path = "/lib-a" };
        var libB = new Library { Name = "LibB", Path = "/lib-b" };
        db.Libraries.AddRange(libA, libB);
        await db.SaveChangesAsync();

        var onlyInA = CreatePost("hash-only-a", (libA.Id, "from_a/a.png"));
        var shared = CreatePost("hash-shared", (libA.Id, "from_a/b.png"), (libB.Id, "from_b/b.png"));
        db.Posts.AddRange(onlyInA, shared);
        await db.SaveChangesAsync();

        var folderTagging = new FolderTaggingService();
        await folderTagging.SyncPostFolderTagsAsync(db, [onlyInA.Id, shared.Id]);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new LibraryService(db, jobService: null!, scopeFactory: null!, folderTagging);
        var result = await service.DeleteLibraryAsync(libA.Id);

        Assert.True(result.IsSuccess, result.Message);
        Assert.False(await db.Libraries.AnyAsync(l => l.Id == libA.Id));
        Assert.False(await db.Posts.AnyAsync(p => p.Id == onlyInA.Id));
        Assert.True(await db.Posts.AnyAsync(p => p.Id == shared.Id));

        var folderTags = await db.PostTags
            .AsNoTracking()
            .Where(pt => pt.PostId == shared.Id && pt.Source == PostTagSource.Folder)
            .Select(pt => pt.Tag.Name)
            .ToListAsync();
        Assert.Equal(["from_b"], folderTags);
    }

    private static Post CreatePost(string hash, params (int LibraryId, string RelativePath)[] files)
    {
        var now = DateTime.UtcNow;
        return new Post
        {
            ContentHash = hash,
            SizeBytes = 123,
            ContentType = "image/png",
            ImportDate = now,
            FileModifiedDate = now,
            PostFiles = files
                .Select(f => new PostFile
                {
                    LibraryId = f.LibraryId,
                    RelativePath = f.RelativePath,
                    FileModifiedDate = now,
                })
                .ToList(),
        };
    }

    private sealed class TestDb : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;

        public DamebooruDbContext Context { get; }

        private TestDb(SqliteConnection connection, DamebooruDbContext context)
        {
            _connection = connection;
            Context = context;
        }

        public static async Task<TestDb> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();

            var options = new DbContextOptionsBuilder<DamebooruDbContext>()
                .UseSqlite(connection)
                .Options;

            var context = new DamebooruDbContext(options);
            await context.Database.MigrateAsync();
            return new TestDb(connection, context);
        }

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }
}
