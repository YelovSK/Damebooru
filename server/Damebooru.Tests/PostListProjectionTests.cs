using Damebooru.Core.Entities;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Tests;

public sealed class PostListProjectionTests
{
    [Fact]
    public async Task GetPostsAsync_ProjectsPostContentAndFirstFile()
    {
        await using var db = await CreateContextAsync();
        var seed = await SeedPostWithFilesAsync(db);
        var service = new PostReadService(db);

        var result = await service.GetPostsAsync(null, offset: 0, limit: 20, CancellationToken.None);

        Assert.True(result.IsSuccess);
        var post = Assert.Single(result.Value!.Items);
        Assert.Equal(seed.PrimaryLibraryId, post.LibraryId);
        Assert.Equal("root/a.png", post.RelativePath);
        Assert.Equal("hash-a", post.ContentHash);
        Assert.Equal("image/png", post.ContentType);
        Assert.Equal(2, post.PostFiles.Count);
    }

    [Fact]
    public async Task GetPostsAsync_UsesOffsetAndLimit()
    {
        await using var db = await CreateContextAsync();
        var library = new Library
        {
            Name = "Library A",
            Path = "A:\\library"
        };

        for (var index = 0; index < 3; index++)
        {
            var fileModifiedDate = new DateTime(2026, 5, 18 + index, 12, 0, 0, DateTimeKind.Utc);
            db.Posts.Add(new Post
            {
                ImportDate = new DateTime(2026, 5, 19, 12, index, 0, DateTimeKind.Utc),
                FileModifiedDate = fileModifiedDate,
                ContentHash = $"hash-{index}",
                SizeBytes = 100 + index,
                Width = 10,
                Height = 20,
                ContentType = "image/png",
                PostFiles =
                {
                    new PostFile
                    {
                        Library = library,
                        RelativePath = $"root/{index}.png",
                        FileModifiedDate = fileModifiedDate,
                    }
                }
            });
        }

        await db.SaveChangesAsync();
        var service = new PostReadService(db);

        var result = await service.GetPostsAsync(null, offset: 1, limit: 1, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Value!.TotalCount);
        Assert.Equal(1, result.Value.Offset);
        Assert.Equal(1, result.Value.Limit);
        var post = Assert.Single(result.Value.Items);
        Assert.Equal("root/1.png", post.RelativePath);
    }

    [Fact]
    public async Task FileModifiedDateTriggers_KeepEarliestFileDateOnPost()
    {
        await using var db = await CreateMigratedContextAsync();
        var library = new Library
        {
            Name = "Library A",
            Path = "A:\\library"
        };
        var post = new Post
        {
            ImportDate = new DateTime(2026, 5, 19, 12, 0, 0, DateTimeKind.Utc),
            ContentHash = "hash-a",
            ContentType = "image/png",
        };

        db.Libraries.Add(library);
        db.Posts.Add(post);
        await db.SaveChangesAsync();

        var firstFile = new PostFile
        {
            PostId = post.Id,
            LibraryId = library.Id,
            RelativePath = "root/a.png",
            FileModifiedDate = new DateTime(2026, 5, 18, 12, 0, 0, DateTimeKind.Utc),
        };
        db.PostFiles.Add(firstFile);
        await db.SaveChangesAsync();
        await db.Entry(post).ReloadAsync();
        Assert.Equal(firstFile.FileModifiedDate, post.FileModifiedDate);

        var secondFile = new PostFile
        {
            PostId = post.Id,
            LibraryId = library.Id,
            RelativePath = "root/b.png",
            FileModifiedDate = new DateTime(2026, 5, 17, 12, 0, 0, DateTimeKind.Utc),
        };
        db.PostFiles.Add(secondFile);
        await db.SaveChangesAsync();
        await db.Entry(post).ReloadAsync();
        Assert.Equal(secondFile.FileModifiedDate, post.FileModifiedDate);

        secondFile.FileModifiedDate = new DateTime(2026, 5, 20, 12, 0, 0, DateTimeKind.Utc);
        await db.SaveChangesAsync();
        await db.Entry(post).ReloadAsync();
        Assert.Equal(firstFile.FileModifiedDate, post.FileModifiedDate);

        db.PostFiles.Remove(firstFile);
        await db.SaveChangesAsync();
        await db.Entry(post).ReloadAsync();
        Assert.Equal(secondFile.FileModifiedDate, post.FileModifiedDate);
    }

    [Fact]
    public async Task BrowseAsync_ShowsTheFileInTheBrowsedLibrary()
    {
        await using var db = await CreateContextAsync();
        var seed = await SeedPostWithFilesAsync(db);
        var service = new LibraryBrowseService(db);

        var result = await service.BrowseAsync(
            seed.SecondaryLibraryId,
            "folder",
            recursive: false,
            page: 1,
            pageSize: 20,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var post = Assert.Single(result.Value!.Posts);
        Assert.Equal(seed.SecondaryLibraryId, post.LibraryId);
        Assert.Equal("Library B", post.LibraryName);
        Assert.Equal("folder/b.png", post.RelativePath);
        Assert.Equal("hash-a", post.ContentHash);
        Assert.Equal(2, post.PostFiles.Count);
    }

    [Theory]
    [InlineData(null, new[] { "both", "sorted" })]
    [InlineData("inbox:true", new[] { "both", "unsorted" })]
    [InlineData("-inbox:true", new[] { "both", "sorted" })]
    public async Task GetPostsAsync_HidesInboxOnlyPostsUnlessAskedFor(string? query, string[] expectedHashes)
    {
        await using var db = await CreateContextAsync();
        var library = new Library { Name = "Library", Path = "A:\\library" };
        var inbox = new Library { Name = "Inbox", Path = "A:\\inbox", Kind = LibraryKind.Inbox };
        AddPost(db, "sorted", library);
        AddPost(db, "unsorted", inbox);
        AddPost(db, "both", library, inbox);
        await db.SaveChangesAsync();
        var service = new PostReadService(db);

        var result = await service.GetPostsAsync(query, offset: 0, limit: 20, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedHashes, result.Value!.Items.Select(p => p.ContentHash).Order());
    }

    private static void AddPost(DamebooruDbContext db, string contentHash, params Library[] libraries)
    {
        var date = new DateTime(2026, 5, 18, 12, 0, 0, DateTimeKind.Utc);
        var post = new Post
        {
            ImportDate = date,
            FileModifiedDate = date,
            ContentHash = contentHash,
            ContentType = "image/png",
        };
        foreach (var library in libraries)
        {
            post.PostFiles.Add(new PostFile
            {
                Library = library,
                RelativePath = $"{contentHash}.png",
                FileModifiedDate = date,
            });
        }

        db.Posts.Add(post);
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

    private static async Task<DamebooruDbContext> CreateMigratedContextAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<DamebooruDbContext>()
            .UseSqlite(connection)
            .Options;

        var context = new DamebooruDbContext(options);
        await context.Database.MigrateAsync();
        return context;
    }

    private static async Task<(int PrimaryLibraryId, int SecondaryLibraryId)> SeedPostWithFilesAsync(DamebooruDbContext db)
    {
        var primaryLibrary = new Library
        {
            Name = "Library A",
            Path = "A:\\library"
        };
        var secondaryLibrary = new Library
        {
            Name = "Library B",
            Path = "B:\\library"
        };
        var post = new Post
        {
            ImportDate = new DateTime(2026, 5, 19, 12, 0, 0, DateTimeKind.Utc),
            FileModifiedDate = new DateTime(2026, 5, 17, 12, 0, 0, DateTimeKind.Utc),
            ContentHash = "hash-a",
            SizeBytes = 100,
            Width = 10,
            Height = 20,
            ContentType = "image/png",
            PostFiles =
            {
                new PostFile
                {
                    Library = primaryLibrary,
                    RelativePath = "root/a.png",
                    FileModifiedDate = new DateTime(2026, 5, 18, 12, 0, 0, DateTimeKind.Utc),
                },
                new PostFile
                {
                    Library = secondaryLibrary,
                    RelativePath = "folder/b.png",
                    FileModifiedDate = new DateTime(2026, 5, 17, 12, 0, 0, DateTimeKind.Utc),
                }
            }
        };

        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return (primaryLibrary.Id, secondaryLibrary.Id);
    }

    [Theory]
    [InlineData("sort:new")]
    [InlineData("sort:old")]
    [InlineData("sort:import-date:asc")]
    [InlineData("sort:import-date:desc")]
    [InlineData("sort:size:asc")]
    [InlineData("sort:size:desc")]
    [InlineData("sort:width:asc")]
    [InlineData("sort:width:desc")]
    [InlineData("sort:height:asc")]
    [InlineData("sort:height:desc")]
    [InlineData("sort:tag-count:asc")]
    [InlineData("sort:tag-count:desc")]
    [InlineData("sort:id:asc")]
    [InlineData("sort:id:desc")]
    public async Task GetPostsAroundAsync_MatchesGetPostsOrderForEverySort(string sortQuery)
    {
        await using var db = await CreateContextAsync();
        var library = new Library { Name = "Lib", Path = "/lib" };
        var tagA = new Tag { Name = "tag_a" };
        var tagB = new Tag { Name = "tag_b" };
        db.Libraries.Add(library);
        db.Tags.AddRange(tagA, tagB);
        await db.SaveChangesAsync();

        var specs = new (int Day, int ImportMinute, long Size, int? Width, int? Height, int TagCount)[]
        {
            (10, 5, 300, null, null, 0),
            (10, 2, 300, null, 100, 1),
            (12, 4, 100, 200, 100, 1),
            (11, 1, 500, 200, null, 2),
            (13, 3, 200, 400, 300, 0),
            (11, 3, 200, 100, 300, 2),
        };

        for (var i = 0; i < specs.Length; i++)
        {
            var s = specs[i];
            var fileDate = new DateTime(2026, 5, s.Day, 12, 0, 0, DateTimeKind.Utc);
            var post = new Post
            {
                ImportDate = new DateTime(2026, 5, 20, 12, s.ImportMinute, 0, DateTimeKind.Utc),
                FileModifiedDate = fileDate,
                ContentHash = $"hash-{i}",
                SizeBytes = s.Size,
                Width = s.Width,
                Height = s.Height,
                ContentType = "image/png",
                PostFiles =
                {
                    new PostFile { LibraryId = library.Id, RelativePath = $"{i}.png", FileModifiedDate = fileDate }
                },
            };

            if (s.TagCount >= 1) post.PostTags.Add(new PostTag { TagId = tagA.Id, Source = PostTagSource.Manual });
            if (s.TagCount >= 2) post.PostTags.Add(new PostTag { TagId = tagB.Id, Source = PostTagSource.Manual });
            db.Posts.Add(post);
        }

        await db.SaveChangesAsync();
        var service = new PostReadService(db);

        var listResult = await service.GetPostsAsync(sortQuery, offset: 0, limit: 20, CancellationToken.None);
        Assert.True(listResult.IsSuccess);
        var orderedIds = listResult.Value!.Items.Select(p => p.Id).ToList();
        Assert.Equal(specs.Length, orderedIds.Count);

        const int window = 2;
        for (var i = 0; i < orderedIds.Count; i++)
        {
            var aroundResult = await service.GetPostsAroundAsync(orderedIds[i], sortQuery, window, before: null, after: null, CancellationToken.None);
            Assert.True(aroundResult.IsSuccess);

            var expectedStart = Math.Max(0, i - window);
            var expectedEnd = Math.Min(orderedIds.Count - 1, i + window);
            var expectedSlice = orderedIds.GetRange(expectedStart, expectedEnd - expectedStart + 1);
            var actualSlice = aroundResult.Value!.Items.Select(p => p.Id).ToList();

            Assert.Equal(expectedSlice, actualSlice);
            Assert.Equal(expectedStart > 0, aroundResult.Value.HasPrevious);
            Assert.Equal(expectedEnd < orderedIds.Count - 1, aroundResult.Value.HasNext);
        }
    }
}
