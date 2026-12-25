using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Infrastructure;
using Damebooru.Processing.Jobs;
using Damebooru.Processing.Scanning;
using Damebooru.Processing.Services;
using Damebooru.Processing.Services.Scanning;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Damebooru.Tests;

public sealed class LibrarySyncServiceTests
{
    [Fact]
    public async Task EnrichmentJobs_ProcessMultipleBatchesAndSkipCompletedPosts()
    {
        await using var h = await SyncHarness.CreateAsync();
        for (var i = 0; i < 101; i++)
        {
            h.WriteFile($"{i}.png", $"content-{i}");
        }
        await h.ScanAsync();
        await h.SetDimensionsAsync("0.png", 50, 50);

        await h.RunEnrichmentAsync(JobMode.Missing);
        var files = await h.GetFilesAsync();
        Assert.Equal(101, files.Count);
        Assert.All(files, file =>
        {
            Assert.Equal(file.RelativePath == "0.png" ? 50 : 10, file.Post.Width);
            Assert.Equal(new byte[32], file.Post.PdqHash256);
        });

        await h.RunEnrichmentAsync(JobMode.All);
        Assert.All(await h.GetFilesAsync(), file => Assert.Equal(10, file.Post.Width));
    }

    [Fact]
    public async Task Scan_ImportsNewFiles_AndGroupsIdenticalContentIntoOnePost()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "one");
        h.WriteFile("b.png", "two");
        h.WriteFile("copy/a.png", "one");

        var result = await h.ScanAsync();

        Assert.Equal(3, result.Added);
        var files = await h.GetFilesAsync();
        Assert.Equal(3, files.Count);
        Assert.Equal(2, files.Select(f => f.PostId).Distinct().Count());
        Assert.Equal(files.Single(f => f.RelativePath == "a.png").PostId, files.Single(f => f.RelativePath == "copy/a.png").PostId);
    }

    [Fact]
    public async Task Scan_RemovesDeletedFile_AndDeletesPostOnlyWhenItHasNoFilesLeft()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("solo.png", "solo");
        h.WriteFile("dup1.png", "dup");
        h.WriteFile("dup2.png", "dup");
        await h.ScanAsync();

        h.DeleteFile("solo.png");
        h.DeleteFile("dup1.png");
        var result = await h.ScanAsync();

        Assert.Equal(2, result.Removed);
        var files = await h.GetFilesAsync();
        Assert.Equal(["dup2.png"], files.Select(f => f.RelativePath));
        Assert.Equal(1, await h.CountPostsAsync());
    }

    [Theory]
    [InlineData(false, LibraryKind.Library)]
    [InlineData(true, LibraryKind.Library)]
    [InlineData(false, LibraryKind.Inbox)]
    public async Task Scan_LastFileLeavesLibrary_ReconcilesPreviousOwner(bool edit, LibraryKind otherKind)
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("old/a.png", "original");
        await h.ScanAsync();
        var postId = Assert.Single(await h.GetFilesAsync()).PostId;
        await h.AddCopyAsync(postId, "other/b.png", otherKind);
        h.WriteFile("unrelated.png", "unrelated");

        if (edit)
        {
            h.WriteFile("old/a.png", "replacement");
        }
        else
        {
            h.DeleteFile("old/a.png");
        }
        await h.ScanAsync();

        Assert.Contains(await h.GetFilesAsync(), f => f.PostId == postId && f.RelativePath == "other/b.png");
        Assert.Equal(otherKind == LibraryKind.Inbox ? [] : h.FolderTagsFor("other/b.png"), await h.GetFolderTagsAsync(postId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Scan_FailsWithoutChanges_WhenLibraryIsMissingOrUnexpectedlyEmpty(bool folderExists)
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "a");
        await h.ScanAsync();

        h.ClearLibrary(folderExists);
        var result = await h.TryScanAsync();

        Assert.False(result.IsSuccess(out _, out var error));
        Assert.Equal(OperationError.ServiceUnavailable, error.Kind);
        Assert.Single(await h.GetFilesAsync());
        Assert.Equal(1, await h.CountPostsAsync());
    }

    [Fact]
    public async Task Scan_AllowsEmptyLibraryWithNothingTracked()
    {
        await using var h = await SyncHarness.CreateAsync();

        Assert.Equal(ScanResult.Empty, await h.ScanAsync());
    }

    [Fact]
    public async Task Scan_AllowsEmptiedInbox()
    {
        await using var h = await SyncHarness.CreateAsync(LibraryKind.Inbox);
        h.WriteFile("a.png", "a");
        await h.ScanAsync();

        h.DeleteFile("a.png");
        var result = await h.ScanAsync();

        Assert.Equal(1, result.Removed);
        Assert.Equal(0, await h.CountPostsAsync());
    }

    [Fact]
    public async Task Scan_DetectsMove_AndKeepsPost()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("old/a.png", "content");
        await h.ScanAsync();
        var postId = (await h.GetFilesAsync()).Single().PostId;

        h.MoveFile("old/a.png", "new/b.png");
        var result = await h.ScanAsync();

        Assert.Equal(1, result.Moved);
        var file = (await h.GetFilesAsync()).Single();
        Assert.Equal("new/b.png", file.RelativePath);
        Assert.Equal(postId, file.PostId);
        Assert.Equal(h.FolderTagsFor("new/b.png"), await h.GetFolderTagsAsync(postId));
    }

    [Fact]
    public async Task Scan_MoveWithContentChange_JoinsPostMatchingNewContent()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "a content");
        h.WriteFile("b.png", "b content, different");
        await h.ScanAsync();
        await h.SetDimensionsAsync("a.png", 100, 100);
        var bPostId = (await h.GetFilesAsync()).Single(f => f.RelativePath == "b.png").PostId;

        h.MoveFile("a.png", "moved/a.png");
        h.WriteFile("moved/a.png", "b content, different");
        await h.ScanAsync();

        var moved = (await h.GetFilesAsync()).Single(f => f.RelativePath == "moved/a.png");
        Assert.Equal(bPostId, moved.PostId);
        Assert.Null(moved.Post.Width);
        Assert.Equal(1, await h.CountPostsAsync());
    }

    [Fact]
    public async Task Scan_ContentChange_UpdatesHashAndResetsMetadata()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "before");
        await h.ScanAsync();
        await h.SetDimensionsAsync("a.png", 100, 100);
        var postId = (await h.GetFilesAsync()).Single().PostId;

        h.WriteFile("a.png", "after, and longer");
        var result = await h.ScanAsync();

        Assert.Equal(1, result.Updated);
        var file = (await h.GetFilesAsync()).Single();
        Assert.Equal(await h.HashAsync("a.png"), file.Post.ContentHash);
        Assert.Null(file.Post.Width);
        Assert.Equal(postId, file.PostId);
    }

    [Fact]
    public async Task Scan_ContentChangeOfOneCopy_SplitsItIntoNewPost()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "same");
        h.WriteFile("b.png", "same");
        await h.ScanAsync();
        var postId = (await h.GetFilesAsync()).First().PostId;

        h.WriteFile("b.png", "edited, and longer");
        await h.ScanAsync();

        var files = await h.GetFilesAsync();
        Assert.Equal(postId, files.Single(f => f.RelativePath == "a.png").PostId);
        Assert.NotEqual(postId, files.Single(f => f.RelativePath == "b.png").PostId);
    }

    [Fact]
    public async Task Scan_ContentChangeToExistingContent_JoinsThatPost()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "a content");
        h.WriteFile("b.png", "b content, different");
        await h.ScanAsync();
        var bPostId = (await h.GetFilesAsync()).Single(f => f.RelativePath == "b.png").PostId;

        h.WriteFile("a.png", "b content, different");
        await h.ScanAsync();

        var files = await h.GetFilesAsync();
        Assert.All(files, f => Assert.Equal(bPostId, f.PostId));
        Assert.Equal(1, await h.CountPostsAsync());
    }

    [Fact]
    public async Task Scan_SkipsIgnoredPaths_AndExcludedFilesWithMatchingHash()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("ignored/a.png", "a");
        h.WriteFile("excluded.png", "excluded");
        h.WriteFile("kept.png", "kept");
        await h.AddIgnoredPathAsync("ignored");
        await h.AddExcludedFileAsync("excluded.png", await h.HashAsync("excluded.png"));

        await h.ScanAsync();

        Assert.Equal(["kept.png"], (await h.GetFilesAsync()).Select(f => f.RelativePath));
    }

    [Fact]
    public async Task Scan_AppliesFolderTags()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("artist name/series/a.png", "a");

        await h.ScanAsync();

        var postId = (await h.GetFilesAsync()).Single().PostId;
        var expected = h.FolderTagsFor("artist name/series/a.png");
        Assert.NotEmpty(expected);
        Assert.Equal(expected, await h.GetFolderTagsAsync(postId));
    }

    [Fact]
    public async Task Scan_InboxGetsNoFolderTags()
    {
        await using var h = await SyncHarness.CreateAsync(LibraryKind.Inbox);
        h.WriteFile("artist name/series/a.png", "a");

        await h.ScanAsync();

        var postId = (await h.GetFilesAsync()).Single().PostId;
        Assert.Empty(await h.GetFolderTagsAsync(postId));
    }

    [Fact]
    public async Task Watcher_ChangedFile_CreatesThenUpdatesPost()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("dir/a.png", "first");

        await h.Sync.ProcessChangedFileAsync(h.Library, h.Item("dir/a.png"), CancellationToken.None);

        var file = (await h.GetFilesAsync()).Single();
        Assert.Equal(await h.HashAsync("dir/a.png"), file.Post.ContentHash);
        Assert.Equal(10, file.Post.Width);
        Assert.Equal(h.FolderTagsFor("dir/a.png"), await h.GetFolderTagsAsync(file.PostId));

        h.WriteFile("dir/a.png", "second, longer");
        await h.Sync.ProcessChangedFileAsync(h.Library, h.Item("dir/a.png"), CancellationToken.None);

        file = (await h.GetFilesAsync()).Single();
        Assert.Equal(await h.HashAsync("dir/a.png"), file.Post.ContentHash);
        Assert.Equal(1, await h.CountPostsAsync());
    }

    [Fact]
    public async Task Watcher_ChangedFile_TrustsTrackedHashWhileSizeAndDateMatch()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "a");
        await h.ScanAsync();
        var originalHash = (await h.GetFilesAsync()).Single().Post.ContentHash;
        var modifiedUtc = File.GetLastWriteTimeUtc(h.Item("a.png").FullPath);
        File.WriteAllText(h.Item("a.png").FullPath, "b");
        File.SetLastWriteTimeUtc(h.Item("a.png").FullPath, modifiedUtc);

        await h.Sync.ProcessChangedFileAsync(h.Library, h.Item("a.png"), CancellationToken.None);

        Assert.Equal(originalHash, (await h.GetFilesAsync()).Single().Post.ContentHash);
    }

    [Fact]
    public async Task Watcher_ChangedFile_JoinsExistingPostWithSameContent()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "same");
        await h.ScanAsync();
        h.WriteFile("b.png", "same");

        await h.Sync.ProcessChangedFileAsync(h.Library, h.Item("b.png"), CancellationToken.None);

        var files = await h.GetFilesAsync();
        Assert.Equal(2, files.Count);
        Assert.Single(files.Select(f => f.PostId).Distinct());
    }

    [Fact]
    public async Task Watcher_ChangedFile_InExcludedPathIsSkipped_AndRemovesTrackedFile()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "a");
        await h.ScanAsync();
        await h.AddExcludedFileAsync("a.png", await h.HashAsync("a.png"));

        await h.Sync.ProcessChangedFileAsync(h.Library, h.Item("a.png"), CancellationToken.None);

        Assert.Empty(await h.GetFilesAsync());
        Assert.Equal(0, await h.CountPostsAsync());
    }

    [Fact]
    public async Task Watcher_DeletedFile_KeepsSharedPostAndReconcilesTags()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("old/a.png", "original");
        await h.ScanAsync();
        var postId = Assert.Single(await h.GetFilesAsync()).PostId;
        await h.AddCopyAsync(postId, "other/b.png", LibraryKind.Library);

        h.DeleteFile("old/a.png");
        await h.Sync.ProcessDeletedFileAsync(h.Library, "old/a.png", CancellationToken.None);

        Assert.Equal(h.FolderTagsFor("other/b.png"), await h.GetFolderTagsAsync(postId));
    }

    [Fact]
    public async Task Watcher_DeletedFile_RemovesFileAndEmptyPost()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "a");
        await h.ScanAsync();

        h.DeleteFile("a.png");
        await h.Sync.ProcessDeletedFileAsync(h.Library, "a.png", CancellationToken.None);

        Assert.Empty(await h.GetFilesAsync());
        Assert.Equal(0, await h.CountPostsAsync());
    }

    [Fact]
    public async Task Watcher_MovedFile_KeepsPostAndUpdatesFolderTags()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("old/a.png", "a");
        await h.ScanAsync();
        var postId = (await h.GetFilesAsync()).Single().PostId;

        h.MoveFile("old/a.png", "new/a.png");
        await h.Sync.ProcessMovedFileAsync(h.Library, "old/a.png", h.Item("new/a.png"), CancellationToken.None);

        var file = (await h.GetFilesAsync()).Single();
        Assert.Equal("new/a.png", file.RelativePath);
        Assert.Equal(postId, file.PostId);
        Assert.Equal(h.FolderTagsFor("new/a.png"), await h.GetFolderTagsAsync(postId));
    }

    [Fact]
    public async Task Watcher_MovedFileOntoTrackedPath_DropsSourceAndUpdatesDestination()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("a.png", "a");
        h.WriteFile("b.png", "b");
        await h.ScanAsync();

        h.DeleteFile("b.png");
        h.MoveFile("a.png", "b.png");
        await h.Sync.ProcessMovedFileAsync(h.Library, "a.png", h.Item("b.png"), CancellationToken.None);

        var file = (await h.GetFilesAsync()).Single();
        Assert.Equal("b.png", file.RelativePath);
        Assert.Equal(await h.HashAsync("b.png"), file.Post.ContentHash);
        Assert.Equal(1, await h.CountPostsAsync());
    }

    [Fact]
    public async Task Watcher_MovedDirectory_RewritesPrefixAndFolderTags()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("old/x/a.png", "a");
        h.WriteFile("old/b.png", "b");
        h.WriteFile("older/c.png", "c");
        await h.ScanAsync();

        h.MoveDirectory("old", "new");
        await h.Sync.ProcessMovedDirectoryAsync(h.Library, "old", "new", CancellationToken.None);

        var files = await h.GetFilesAsync();
        Assert.Equal(["new/b.png", "new/x/a.png", "older/c.png"], files.Select(f => f.RelativePath).Order());
        var moved = files.Single(f => f.RelativePath == "new/x/a.png");
        Assert.Equal(h.FolderTagsFor("new/x/a.png"), await h.GetFolderTagsAsync(moved.PostId));
    }

    [Fact]
    public async Task Watcher_DeletedDirectory_RemovesFilesUnderPrefixOnly()
    {
        await using var h = await SyncHarness.CreateAsync();
        h.WriteFile("gone/a.png", "a");
        h.WriteFile("gone/sub/b.png", "b");
        h.WriteFile("gone2/c.png", "c");
        await h.ScanAsync();

        await h.Sync.ProcessDeletedDirectoryAsync(h.Library, "gone", CancellationToken.None);

        Assert.Equal(["gone2/c.png"], (await h.GetFilesAsync()).Select(f => f.RelativePath));
        Assert.Equal(1, await h.CountPostsAsync());
    }

    private sealed class SyncHarness : IAsyncDisposable
    {
        private readonly string _root;
        private readonly SqliteConnection _connection;
        private readonly ServiceProvider _provider;
        private readonly ContentHasher _hasher = new();

        private SyncHarness(string root, SqliteConnection connection, ServiceProvider provider, Library library)
        {
            _root = root;
            _connection = connection;
            _provider = provider;
            Library = library;
            Sync = provider.GetRequiredService<ILibrarySyncProcessor>();
        }

        public Library Library { get; }
        public ILibrarySyncProcessor Sync { get; }
        private string LibraryPath => Path.Combine(_root, "library");

        public static async Task<SyncHarness> CreateAsync(LibraryKind kind = LibraryKind.Library)
        {
            var root = Path.Combine(Path.GetTempPath(), "damebooru-sync-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "library"));

            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<DamebooruDbContext>(options => options.UseSqlite(connection));
            services.AddSingleton<IOptions<DamebooruConfig>>(Options.Create(new DamebooruConfig()));
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(root));
            services.AddSingleton<IHasherService, ContentHasher>();
            services.AddSingleton<IMediaSource, FileSystemMediaSource>();
            services.AddSingleton<IFileIdentityResolver, PlatformFileIdentityResolver>();
            services.AddSingleton<IMediaFileProcessor, StubMediaFileProcessor>();
            services.AddSingleton<ISimilarityService, StubSimilarityService>();
            services.AddSingleton<GeneratedImagePaths>();
            services.AddSingleton<MediaEnrichmentService>();
            services.AddTransient<FolderTaggingService>();
            services.AddSingleton<ILibrarySyncProcessor, LibrarySyncService>();
            var provider = services.BuildServiceProvider();

            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
            await db.Database.MigrateAsync();
            var library = new Library { Name = "Library", Path = Path.Combine(root, "library"), Kind = kind };
            db.Libraries.Add(library);
            await db.SaveChangesAsync();

            return new SyncHarness(root, connection, provider, library);
        }

        public async Task RunEnrichmentAsync(JobMode mode)
        {
            var context = new JobContext { Mode = mode };
            ResultAssert.Success(await ActivatorUtilities.CreateInstance<ExtractMetadataJob>(_provider).ExecuteAsync(context));
            ResultAssert.Success(await ActivatorUtilities.CreateInstance<ComputeSimilarityJob>(_provider).ExecuteAsync(context));
        }

        public async Task<ScanResult> ScanAsync()
            => ResultAssert.Success(await TryScanAsync());

        public Task<Result<ScanResult>> TryScanAsync()
            => Sync.ProcessDirectoryAsync(Library, LibraryPath);

        public void ClearLibrary(bool keepFolder)
        {
            Directory.Delete(LibraryPath, recursive: true);
            if (keepFolder)
            {
                Directory.CreateDirectory(LibraryPath);
            }
        }

        public void WriteFile(string relativePath, string content)
        {
            var path = FullPath(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(content.Length));
        }

        public void DeleteFile(string relativePath) => File.Delete(FullPath(relativePath));

        public void MoveFile(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FullPath(to))!);
            File.Move(FullPath(from), FullPath(to));
        }

        public void MoveDirectory(string from, string to) => Directory.Move(FullPath(from), FullPath(to));

        public MediaSourceItem Item(string relativePath)
        {
            var info = new FileInfo(FullPath(relativePath));
            return new MediaSourceItem
            {
                FullPath = info.FullName,
                RelativePath = relativePath,
                SizeBytes = info.Length,
                LastModifiedUtc = info.LastWriteTimeUtc,
            };
        }

        public Task<string> HashAsync(string relativePath)
            => _hasher.ComputeContentHashAsync(FullPath(relativePath));

        public List<string> FolderTagsFor(string relativePath)
            => FolderTaggingService.GetFolderTags(relativePath).Order().ToList();

        public Task<List<PostFile>> GetFilesAsync()
            => QueryAsync(db => db.PostFiles.AsNoTracking().Include(f => f.Post).OrderBy(f => f.RelativePath).ToListAsync());

        public Task<int> CountPostsAsync()
            => QueryAsync(db => db.Posts.CountAsync());

        public Task<List<string>> GetFolderTagsAsync(int postId)
            => QueryAsync(db => db.PostTags
                .Where(pt => pt.PostId == postId && pt.Source == PostTagSource.Folder)
                .Select(pt => pt.Tag.Name)
                .OrderBy(name => name)
                .ToListAsync());

        public Task AddCopyAsync(int postId, string path, LibraryKind kind)
            => QueryAsync(db =>
            {
                db.PostFiles.Add(new PostFile
                {
                    PostId = postId,
                    Library = new Library { Name = "Other", Path = Path.Combine(_root, "other"), Kind = kind },
                    RelativePath = path,
                });
                return db.SaveChangesAsync();
            });

        public Task SetDimensionsAsync(string relativePath, int width, int height)
            => QueryAsync(db => db.Posts
                .Where(p => p.PostFiles.Any(f => f.RelativePath == relativePath))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Width, width).SetProperty(p => p.Height, height)));

        public Task AddIgnoredPathAsync(string prefix)
            => QueryAsync(db =>
            {
                db.LibraryIgnoredPaths.Add(new LibraryIgnoredPath { LibraryId = Library.Id, RelativePathPrefix = prefix });
                return db.SaveChangesAsync();
            });

        public Task AddExcludedFileAsync(string relativePath, string hash)
            => QueryAsync(db =>
            {
                db.ExcludedFiles.Add(new ExcludedFile { LibraryId = Library.Id, RelativePath = relativePath, ContentHash = hash, Reason = "test" });
                return db.SaveChangesAsync();
            });

        private async Task<T> QueryAsync<T>(Func<DamebooruDbContext, Task<T>> query)
        {
            await using var scope = _provider.CreateAsyncScope();
            return await query(scope.ServiceProvider.GetRequiredService<DamebooruDbContext>());
        }

        private string FullPath(string relativePath) => Path.Combine(LibraryPath, relativePath);

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            await _connection.DisposeAsync();
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
