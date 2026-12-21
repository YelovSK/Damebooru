using Damebooru.Core.Entities;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Damebooru.Processing.Services.Duplicates;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Tests;

public class DuplicateWriteServiceTests
{
    [Fact]
    public async Task RemoveDuplicateAsync_DeleteFiles_DeletesPostAndItsFile()
    {
        var libraryPath = Path.Combine(Path.GetTempPath(), $"damebooru-duplicate-delete-{Guid.NewGuid():N}");
        Directory.CreateDirectory(libraryPath);

        try
        {
            await using var db = await CreateContextAsync();

            var deletePath = Path.Combine(libraryPath, "delete.png");
            var keepPath = Path.Combine(libraryPath, "keep.png");
            await File.WriteAllBytesAsync(deletePath, [1, 2, 3]);
            await File.WriteAllBytesAsync(keepPath, [4, 5, 6]);

            var library = new Library { Name = "Library", Path = libraryPath };
            db.Libraries.Add(library);
            await db.SaveChangesAsync();

            var deletePost = CreatePost(library.Id, "delete.png", "hash-delete", DateTime.UtcNow);
            var keepPost = CreatePost(library.Id, "keep.png", "hash-keep", DateTime.UtcNow.AddMinutes(1));
            db.Posts.AddRange(deletePost, keepPost);
            await db.SaveChangesAsync();

            db.ChangeTracker.Clear();

            var service = CreateService(db);
            ResultAssert.Success(await service.RemoveDuplicateAsync(deletePost.Id, deleteFiles: true));

            Assert.False(File.Exists(deletePath));
            Assert.True(File.Exists(keepPath));
            Assert.False(await db.Posts.AnyAsync(p => p.Id == deletePost.Id));
            Assert.True(await db.Posts.AnyAsync(p => p.Id == keepPost.Id));
        }
        finally
        {
            if (Directory.Exists(libraryPath))
            {
                Directory.Delete(libraryPath, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DeleteExactDuplicateFileAsync_DeletesPostWhenItsLastFileIsDeleted()
    {
        var libraryPath = Path.Combine(Path.GetTempPath(), $"damebooru-exact-delete-{Guid.NewGuid():N}");
        Directory.CreateDirectory(libraryPath);

        try
        {
            await using var db = await CreateContextAsync();

            var deletePath = Path.Combine(libraryPath, "delete.png");
            await File.WriteAllBytesAsync(deletePath, [1, 2, 3]);

            var library = new Library { Name = "Library", Path = libraryPath };
            db.Libraries.Add(library);
            await db.SaveChangesAsync();

            var post = CreatePost(library.Id, "delete.png", "same-hash", DateTime.UtcNow);
            db.Posts.Add(post);
            await db.SaveChangesAsync();
            var postFileId = post.PostFiles.Single().Id;
            db.ChangeTracker.Clear();

            var service = CreateService(db);
            ResultAssert.Success(await service.DeleteExactDuplicateFileAsync(postFileId));

            Assert.False(File.Exists(deletePath));
            Assert.False(await db.Posts.AnyAsync(p => p.Id == post.Id));
            Assert.False(await db.PostFiles.AnyAsync(pf => pf.Id == postFileId));
        }
        finally
        {
            if (Directory.Exists(libraryPath))
            {
                Directory.Delete(libraryPath, recursive: true);
            }
        }
    }

    [Fact]
    public async Task MergeDuplicatesAsync_MergesMetadataIntoKeptPost()
    {
        await using var db = await CreateContextAsync();

        var library = new Library { Name = "Library", Path = Path.GetTempPath() };
        var manualTag = new Tag { Name = "manual", Category = TagCategoryKind.General };
        var folderTag = new Tag { Name = "other_folder", Category = TagCategoryKind.General };
        db.Libraries.Add(library);
        db.Tags.AddRange(manualTag, folderTag);
        await db.SaveChangesAsync();

        var keepPost = CreatePost(library.Id, "keep.png", "hash-a", DateTime.UtcNow);
        var removePost = CreatePost(library.Id, "other_folder/remove.png", "hash-b", DateTime.UtcNow);
        keepPost.Rating = PostRating.General;
        keepPost.RatingSource = PostRatingSource.Ai;
        keepPost.Sources = [new PostSource { Url = "https://a.example", Order = 0 }];
        removePost.IsFavorite = true;
        removePost.Rating = PostRating.Explicit;
        removePost.RatingSource = PostRatingSource.Danbooru;
        removePost.Sources =
        [
            new PostSource { Url = "https://a.example", Order = 0 },
            new PostSource { Url = "https://b.example", Order = 1 },
        ];
        removePost.PostTags =
        [
            new PostTag { TagId = manualTag.Id, Source = PostTagSource.Manual },
            new PostTag { TagId = folderTag.Id, Source = PostTagSource.Folder },
        ];
        db.Posts.AddRange(keepPost, removePost);
        await db.SaveChangesAsync();

        db.ChangeTracker.Clear();

        var service = CreateService(db);
        ResultAssert.Success(await service.MergeDuplicatesAsync(keepPost.Id, [removePost.Id], deleteFiles: false));

        db.ChangeTracker.Clear();
        var kept = await db.Posts.Include(p => p.PostTags).Include(p => p.Sources).SingleAsync(p => p.Id == keepPost.Id);
        Assert.True(kept.IsFavorite);
        Assert.Equal(PostRating.Explicit, kept.Rating);
        Assert.Equal(PostRatingSource.Danbooru, kept.RatingSource);
        Assert.Equal([manualTag.Id], kept.PostTags.Select(pt => pt.TagId));
        Assert.Equal(["https://a.example", "https://b.example"], kept.Sources.OrderBy(s => s.Order).Select(s => s.Url));
        Assert.False(await db.Posts.AnyAsync(p => p.Id == removePost.Id));
        Assert.Equal("other_folder/remove.png", (await db.ExcludedFiles.SingleAsync()).RelativePath);
    }

    [Fact]
    public async Task MergeDuplicatesAsync_KeptPostTakesOverVariantsOfRemovedPost()
    {
        await using var db = await CreateContextAsync();
        var (kept, copy, variant) = await SeedThreePostsAsync(db);
        ResultAssert.Success(await new PostRelationService(db).MarkVariantsAsync([copy, variant]));

        ResultAssert.Success(await CreateService(db).MergeDuplicatesAsync(kept, [copy], deleteFiles: false));

        var group = await db.VariantGroups.Select(g => g.Posts.Select(p => p.Id).Order().ToList()).SingleAsync();
        Assert.Equal([kept, variant], group);
    }

    [Fact]
    public async Task MergeDuplicatesAsync_PostsMarkedAsVariants_RemovesNothing()
    {
        await using var db = await CreateContextAsync();
        var (kept, variant, copy) = await SeedThreePostsAsync(db);
        ResultAssert.Success(await new PostRelationService(db).MarkVariantsAsync([kept, variant]));

        var result = await CreateService(db).MergeDuplicatesAsync(kept, [variant, copy], deleteFiles: false);

        Assert.True(result is Error { Kind: OperationError.InvalidInput });
        Assert.Equal(3, await db.Posts.CountAsync());
    }

    private static DuplicateWriteService CreateService(DamebooruDbContext db)
        => new(db, new FolderTaggingService(), new PostRelationService(db));

    private static async Task<(int, int, int)> SeedThreePostsAsync(DamebooruDbContext db)
    {
        var library = new Library { Name = "Library", Path = Path.GetTempPath() };
        db.Libraries.Add(library);
        await db.SaveChangesAsync();

        var posts = new[] { "a", "b", "c" }.Select(name => CreatePost(library.Id, $"{name}.png", $"hash-{name}", DateTime.UtcNow)).ToList();
        db.Posts.AddRange(posts);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return (posts[0].Id, posts[1].Id, posts[2].Id);
    }

    private static async Task<DamebooruDbContext> CreateContextAsync()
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

    private static Post CreatePost(int libraryId, string relativePath, string contentHash, DateTime timestamp)
        => new()
        {
            ImportDate = timestamp,
            ContentHash = contentHash,
            SizeBytes = 100,
            Width = 100,
            Height = 100,
            ContentType = "image/png",
            PostFiles =
            [
                new PostFile
                {
                    LibraryId = libraryId,
                    RelativePath = relativePath,
                    FileModifiedDate = timestamp,
                },
            ],
        };
}
