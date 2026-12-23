using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Services.AutoTagging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Damebooru.Tests;

public sealed class AutoTagScanServiceTests : IDisposable
{
    private readonly string _libraryPath = Path.Combine(Path.GetTempPath(), "damebooru-autotag-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ScanPostAsync_PermanentFailure_MovesOnAndIsNotRetriedLater()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        var sauceNao = new FakeDiscoveryClient(AutoTagProvider.SauceNao, new ExternalProviderException(AutoTagProvider.SauceNao, "Image too small.", rejectsImage: true));
        var iqdb = new FakeDiscoveryClient(AutoTagProvider.Iqdb);
        var service = CreateService(db, sauceNao, iqdb);

        ResultAssert.Success(await service.ScanPostAsync(postId));
        ResultAssert.Success(await service.ScanPostAsync(postId));

        Assert.Equal(1, sauceNao.Calls);
        Assert.Equal(1, iqdb.Calls);
        var sauceNaoStep = await db.PostAutoTagScanSteps.SingleAsync(step => step.Provider == AutoTagProvider.SauceNao && step.Kind == AutoTagScanStepKind.Discovery);
        Assert.Equal(AutoTagScanStepStatus.PermanentFailure, sauceNaoStep.Status);
        Assert.Equal(1, sauceNaoStep.AttemptCount);
    }

    [Fact]
    public async Task ScanPostAsync_RetryableRefreshFailure_DoesNotApplyEmptyMetadata()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        var iqdb = new FakeDiscoveryClient(AutoTagProvider.Iqdb);
        var initial = CreateService(db, new FakeDiscoveryClient(AutoTagProvider.SauceNao), iqdb);
        Assert.True(ResultAssert.Success(await initial.ScanPostAsync(postId)).ShouldApply);

        var failing = CreateService(db, new FakeDiscoveryClient(AutoTagProvider.SauceNao, new HttpRequestException()), iqdb);
        var refresh = ResultAssert.Success(await failing.ScanPostAsync(postId, forceRefresh: true));
        Assert.Null(refresh.Directive);
        Assert.False(refresh.ShouldApply);
        Assert.False(ResultAssert.Success(await failing.ScanPostAsync(postId)).ShouldApply);
        Assert.Equal(1, iqdb.Calls);
        Assert.All(await db.PostAutoTagScanSteps.Where(s => s.Kind == AutoTagScanStepKind.Metadata).ToListAsync(),
            step => Assert.Equal(AutoTagScanStepStatus.Pending, step.Status));
    }

    [Fact]
    public async Task ScanPostAsync_ForcedRefreshAfterEdit_RecomputesMd5()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        var service = CreateService(db, new FakeDiscoveryClient(AutoTagProvider.SauceNao), new FakeDiscoveryClient(AutoTagProvider.Iqdb));
        ResultAssert.Success(await service.ScanPostAsync(postId));

        await File.WriteAllTextAsync(Path.Combine(_libraryPath, "a.png"), "abc");
        (await db.Posts.SingleAsync()).ContentHash = "changed";
        await db.SaveChangesAsync();
        ResultAssert.Success(await service.ScanPostAsync(postId, forceRefresh: true));

        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", await db.PostAutoTagScans.Select(s => s.Md5Hash).SingleAsync());
    }

    [Theory]
    [MemberData(nameof(RetryableFailures))]
    public async Task ScanPostAsync_FailuresOtherThanImageRejection_AreRetryable(Exception failure)
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        var service = CreateService(db, new FakeDiscoveryClient(AutoTagProvider.SauceNao, failure));

        ResultAssert.Success(await service.ScanPostAsync(postId));

        var step = await db.PostAutoTagScanSteps.SingleAsync(step => step.Provider == AutoTagProvider.SauceNao && step.Kind == AutoTagScanStepKind.Discovery);
        Assert.Equal(AutoTagScanStepStatus.RetryableFailure, step.Status);
        Assert.NotNull(step.NextRetryAtUtc);
    }

    [Fact]
    public async Task ScanPostAsync_VideoFoundOnABooru_SkipsReverseImageSearch()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db, "a.mp4", "video/mp4");
        var sauceNao = new FakeDiscoveryClient(AutoTagProvider.SauceNao);
        var iqdb = new FakeDiscoveryClient(AutoTagProvider.Iqdb);
        var danbooru = new FakeDiscoveryClient(AutoTagProvider.Danbooru, matches: [new DiscoveredUrlMatch("Danbooru/1", 100m)]);
        var gelbooru = new FakeDiscoveryClient(AutoTagProvider.Gelbooru);
        var service = CreateService(db, "https://cdn.example/a.mp4", sauceNao, iqdb, danbooru, gelbooru);

        var result = ResultAssert.Success(await service.ScanPostAsync(postId));

        Assert.Equal(AutoTagScanStatus.Completed, result.Status);
        Assert.Equal((0, 0, 1, 1), (sauceNao.Calls, iqdb.Calls, danbooru.Calls, gelbooru.Calls));
    }

    [Fact]
    public async Task ScanPostAsync_VideoNotOnABooru_SearchesByATemporaryFrame()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db, "a.mp4", "video/mp4");
        var sauceNao = new FakeDiscoveryClient(AutoTagProvider.SauceNao);
        var service = CreateService(db, sauceNao, new FakeDiscoveryClient(AutoTagProvider.Iqdb));

        ResultAssert.Success(await service.ScanPostAsync(postId));

        Assert.Equal("image/png", sauceNao.LastContext!.ContentType);
        Assert.Equal("frame", sauceNao.LastFileContent);
        Assert.False(File.Exists(sauceNao.LastContext.FilePath));
    }

    [Theory]
    [InlineData("a.mp4", "video/mp4", "https://cdn.example/b.jpg", null)]
    [InlineData("a.mp4", "video/mp4", null, null)]
    [InlineData("a.mp4", "video/mp4", "https://cdn.example/b.webm?download=1", 4000)]
    [InlineData("a.png", "image/png", "https://cdn.example/b.jpg", 4000)]
    public async Task ScanPostAsync_KeepsBooruFileSizeOnlyWhenItCanReplaceThePost(string fileName, string contentType, string? booruFileUrl, int? expectedWidth)
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db, fileName, contentType);
        var service = CreateService(
            db,
            booruFileUrl,
            new FakeDiscoveryClient(AutoTagProvider.SauceNao, matches: [new DiscoveredUrlMatch("Danbooru/1", 90m)]),
            new FakeDiscoveryClient(AutoTagProvider.Iqdb));

        ResultAssert.Success(await service.ScanPostAsync(postId));

        var step = await db.PostAutoTagScanSteps.SingleAsync(s => s.Provider == AutoTagProvider.Danbooru && s.Kind == AutoTagScanStepKind.Metadata);
        Assert.Equal(AutoTagScanStepStatus.Succeeded, step.Status);
        Assert.Equal(expectedWidth, step.FileWidth);
    }

    public static TheoryData<Exception> RetryableFailures() => new()
    {
        new ExternalProviderException(AutoTagProvider.SauceNao, "HTTP 502"),
        new System.Text.Json.JsonException("'<' is an invalid start of a value."),
        new InvalidOperationException("Unexpected bug."),
    };

    private static AutoTagScanService CreateService(DamebooruDbContext db, params FakeDiscoveryClient[] clients)
        => CreateService(db, booruFileUrl: null, clients);

    private static AutoTagScanService CreateService(DamebooruDbContext db, string? booruFileUrl, params FakeDiscoveryClient[] clients)
    {
        IExternalPostDiscoveryClient[] discovery =
        [
            .. clients,
            .. new[] { AutoTagProvider.Danbooru, AutoTagProvider.Gelbooru }
                .Except(clients.Select(client => client.Provider))
                .Select(provider => new FakeDiscoveryClient(provider)),
        ];
        IExternalPostMetadataClient[] metadata =
        [
            new FakeMetadataClient(AutoTagProvider.Danbooru, booruFileUrl),
            new FakeMetadataClient(AutoTagProvider.Gelbooru, booruFileUrl),
        ];

        return new AutoTagScanService(
            db,
            discovery,
            metadata,
            new AutoTagDiscoverySettingsService(db),
            new StubMediaFileProcessor(),
            new DamebooruConfig(),
            NullLogger<AutoTagScanService>.Instance);
    }

    private async Task<int> SeedPostAsync(DamebooruDbContext db, string fileName = "a.png", string contentType = "image/png")
    {
        Directory.CreateDirectory(_libraryPath);
        await File.WriteAllBytesAsync(Path.Combine(_libraryPath, fileName), [1, 2, 3]);

        var library = new Library { Name = "Library", Path = _libraryPath };
        db.Libraries.Add(library);
        await db.SaveChangesAsync();

        var post = new Post
        {
            ImportDate = DateTime.UtcNow,
            ContentHash = "hash",
            ContentType = contentType,
            PostFiles = [new PostFile { LibraryId = library.Id, RelativePath = fileName }],
        };
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post.Id;
    }

    private static async Task<DamebooruDbContext> CreateContextAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var context = new DamebooruDbContext(new DbContextOptionsBuilder<DamebooruDbContext>().UseSqlite(connection).Options);
        await context.Database.MigrateAsync();
        return context;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_libraryPath, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class FakeDiscoveryClient(AutoTagProvider provider, Exception? failure = null, DiscoveredUrlMatch[]? matches = null) : IExternalPostDiscoveryClient
    {
        public int Calls { get; private set; }
        public PostDiscoveryContext? LastContext { get; private set; }
        public string? LastFileContent { get; private set; }
        public AutoTagProvider Provider => provider;

        public Task<ExternalDiscoveryResult> DiscoverAsync(PostDiscoveryContext context, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastContext = context;
            LastFileContent = File.ReadAllText(context.FilePath);
            if (failure != null)
            {
                throw failure;
            }

            return Task.FromResult(new ExternalDiscoveryResult(matches ?? []));
        }
    }

    private sealed class FakeMetadataClient(AutoTagProvider provider, string? fileUrl) : IExternalPostMetadataClient
    {
        public AutoTagProvider Provider => provider;
        public ExternalPostReference? TryParseReference(string url, decimal score)
            => url.StartsWith($"{provider}/") ? new ExternalPostReference(provider, 1, url, score) : null;
        public Task<ExternalPostDetails?> GetPostDetailsAsync(long postId, CancellationToken cancellationToken = default)
            => Task.FromResult<ExternalPostDetails?>(new ExternalPostDetails(
                provider, postId, $"{provider}/{postId}", [], [], null, new ExternalPostFile(4000, 3000, null, fileUrl)));
        public Task<HttpResponseMessage> GetFileAsync(string url, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
