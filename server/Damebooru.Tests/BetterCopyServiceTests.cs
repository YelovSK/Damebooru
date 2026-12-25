using System.Text;
using Damebooru.Core.Config;
using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Infrastructure;
using Damebooru.Processing.Scanning;
using Damebooru.Processing.Services;
using Damebooru.Processing.Services.Scanning;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Damebooru.Tests;

public sealed class BetterCopyServiceTests
{
    [Fact]
    public async Task Replace_SwapsTheFileUnderTheBooruName_KeepingPostTagsAndModifiedTime()
    {
        await using var h = await Harness.CreateAsync();
        h.WriteFile("art/twitter - someone - 123.jpg", "old");
        var modifiedUtc = File.GetLastWriteTimeUtc(h.FullPath("art/twitter - someone - 123.jpg"));
        var post = await h.IndexAsync();
        await h.AddManualTagAsync(post.Id, "keep_me");
        h.Booru.Set(1234, "https://cdn.example/original/ab/cd/abcd.png", "new and better", "waligner");

        ResultAssert.Success(await h.ReplaceAsync(post.Id));

        var newPath = h.FullPath("art/danbooru - waligner - 1234.png");
        Assert.Equal("new and better", File.ReadAllText(newPath));
        Assert.Equal(modifiedUtc, File.GetLastWriteTimeUtc(newPath));
        Assert.False(File.Exists(h.FullPath("art/twitter - someone - 123.jpg")));
        Assert.Empty(Directory.GetFiles(h.FullPath("art"), "*.tmp"));

        var file = Assert.Single(await h.GetFilesAsync());
        Assert.Equal(post.Id, file.PostId);
        Assert.Equal("art/danbooru - waligner - 1234.png", file.RelativePath);
        var after = await h.GetPostAsync(post.Id);
        Assert.NotEqual(post.ContentHash, after.ContentHash);
        Assert.Equal("image/png", after.ContentType);
        Assert.NotNull(after.Width);
        Assert.Contains("keep_me", await h.GetTagsAsync(post.Id));

        await h.Sync.ProcessChangedFileAsync(h.Library, h.Item("art/danbooru - waligner - 1234.png"), CancellationToken.None);
        await h.Sync.ProcessDeletedFileAsync(h.Library, "art/twitter - someone - 123.jpg", CancellationToken.None);
        Assert.Equal(file.PostId, Assert.Single(await h.GetFilesAsync()).PostId);
        Assert.Equal(after.ContentHash, (await h.GetPostAsync(post.Id)).ContentHash);
    }

    [Fact]
    public async Task Replace_OverwritesAFileThatAlreadyHasTheBooruName()
    {
        await using var h = await Harness.CreateAsync();
        h.WriteFile("danbooru - waligner - 1234.jpg", "old");
        var post = await h.IndexAsync();
        h.Booru.Set(1234, "https://cdn.example/abcd.jpg", "new and better", "waligner");

        ResultAssert.Success(await h.ReplaceAsync(post.Id));

        Assert.Equal("new and better", File.ReadAllText(h.FullPath("danbooru - waligner - 1234.jpg")));
        Assert.Empty(Directory.GetFiles(h.Library.Path, "*.tmp"));
        Assert.Equal("danbooru - waligner - 1234.jpg", Assert.Single(await h.GetFilesAsync()).RelativePath);
    }

    [Fact]
    public async Task Replace_RefusesAFileThatIsAlreadyAPost()
    {
        await using var h = await Harness.CreateAsync();
        h.WriteFile("a.jpg", "old");
        h.WriteFile("elsewhere/b.png", "new and better");
        var post = await h.IndexAsync("a.jpg");
        h.Booru.Set(1234, "https://cdn.example/abcd.png", "new and better", "waligner");

        var result = await h.ReplaceAsync(post.Id);

        var error = Assert.IsType<Error>(result.Value);
        Assert.Equal(OperationError.Conflict, error.Kind);
        Assert.Equal("old", File.ReadAllText(h.FullPath("a.jpg")));
        Assert.Empty(Directory.GetFiles(h.Library.Path, "*.tmp", SearchOption.AllDirectories));
        Assert.Equal(post.ContentHash, (await h.GetPostAsync(post.Id)).ContentHash);
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly string _root;
        private readonly SqliteConnection _connection;
        private readonly ServiceProvider _provider;

        private Harness(string root, SqliteConnection connection, ServiceProvider provider, Library library)
        {
            _root = root;
            _connection = connection;
            _provider = provider;
            Library = library;
            Sync = provider.GetRequiredService<ILibrarySyncProcessor>();
            Booru = (FakeBooru)provider.GetRequiredService<IExternalPostMetadataClient>();
        }

        public Library Library { get; }
        public ILibrarySyncProcessor Sync { get; }
        public FakeBooru Booru { get; }

        public static async Task<Harness> CreateAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), "damebooru-better-copy-tests", Guid.NewGuid().ToString("N"));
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
            services.AddSingleton<IJobService, IdleJobService>();
            services.AddSingleton<IExternalPostMetadataClient, FakeBooru>();
            services.AddSingleton<GeneratedImagePaths>();
            services.AddSingleton<MediaEnrichmentService>();
            services.AddTransient<FolderTaggingService>();
            services.AddSingleton<ILibrarySyncProcessor, LibrarySyncService>();
            services.AddScoped<BetterCopyService>();
            var provider = services.BuildServiceProvider();

            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
            await db.Database.MigrateAsync();
            var library = new Library { Name = "Library", Path = Path.Combine(root, "library") };
            db.Libraries.Add(library);
            await db.SaveChangesAsync();

            return new Harness(root, connection, provider, library);
        }

        /// <summary>
        /// Scans the library and gives the post a smaller size than the booru's, so the booru post counts as a better copy.
        /// </summary>
        public async Task<Post> IndexAsync(string? relativePath = null)
        {
            ResultAssert.Success(await Sync.ProcessDirectoryAsync(Library, Library.Path));
            await using var scope = _provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
            var post = await db.Posts
                .Where(p => relativePath == null || p.PostFiles.Any(pf => pf.RelativePath == relativePath))
                .SingleAsync();
            post.Width = 10;
            post.Height = 10;
            db.PostAutoTagScans.Add(new PostAutoTagScan
            {
                PostId = post.Id,
                ContentHash = post.ContentHash,
                Steps =
                [
                    new PostAutoTagScanStep
                    {
                        Provider = AutoTagProvider.Danbooru,
                        Kind = AutoTagScanStepKind.Metadata,
                        ExternalPostId = 1234,
                        FileWidth = 100,
                        FileHeight = 100,
                    },
                ],
            });
            await db.SaveChangesAsync();
            return post;
        }

        public async Task<Result<PostDto>> ReplaceAsync(int postId)
        {
            await using var scope = _provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<BetterCopyService>()
                .ReplaceAsync(postId, AutoTagProvider.Danbooru, CancellationToken.None);
        }

        public void WriteFile(string relativePath, string content)
        {
            var path = FullPath(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 1, 12, 0, content.Length, DateTimeKind.Utc));
        }

        public string FullPath(string relativePath) => Path.Combine(Library.Path, relativePath);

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

        public Task<List<PostFile>> GetFilesAsync()
            => QueryAsync(db => db.PostFiles.AsNoTracking().OrderBy(f => f.Id).ToListAsync());

        public Task<Post> GetPostAsync(int postId)
            => QueryAsync(db => db.Posts.AsNoTracking().SingleAsync(p => p.Id == postId));

        public Task<List<string>> GetTagsAsync(int postId)
            => QueryAsync(db => db.PostTags.Where(pt => pt.PostId == postId).Select(pt => pt.Tag.Name).ToListAsync());

        public Task AddManualTagAsync(int postId, string name)
            => QueryAsync(db =>
            {
                db.PostTags.Add(new PostTag { PostId = postId, Tag = new Tag { Name = name }, Source = PostTagSource.Manual });
                return db.SaveChangesAsync();
            });

        private async Task<T> QueryAsync<T>(Func<DamebooruDbContext, Task<T>> query)
        {
            await using var scope = _provider.CreateAsyncScope();
            return await query(scope.ServiceProvider.GetRequiredService<DamebooruDbContext>());
        }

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

    private sealed class FakeBooru : IExternalPostMetadataClient
    {
        private ExternalPostDetails? _details;
        private string _content = string.Empty;

        public AutoTagProvider Provider => AutoTagProvider.Danbooru;

        public void Set(long postId, string fileUrl, string content, string artist)
        {
            _details = new ExternalPostDetails(
                Provider,
                postId,
                $"https://danbooru.example/posts/{postId}",
                [],
                [new ExternalTagData(artist, TagCategoryKind.Artist), new ExternalTagData("1girl", TagCategoryKind.General)],
                null,
                new ExternalPostFile(100, 100, content.Length, fileUrl));
            _content = content;
        }

        public ExternalPostReference? TryParseReference(string url, decimal score) => null;

        public Task<ExternalPostDetails?> GetPostDetailsAsync(long postId, CancellationToken cancellationToken = default)
            => Task.FromResult(_details?.PostId == postId ? _details : null);

        public Task<HttpResponseMessage> GetFileAsync(string url, CancellationToken cancellationToken = default)
            => Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(_content)) });
    }
}
