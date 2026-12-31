using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Services.AutoTagging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Damebooru.Tests;

public sealed class BooruTaggingServiceTests : IDisposable
{
    private readonly string _libraryPath = Path.Combine(Path.GetTempPath(), "damebooru-autotag-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeSearchClient _sauceNao = new(AutoTagProvider.SauceNao);
    private readonly FakeSearchClient _iqdb = new(AutoTagProvider.Iqdb);
    private readonly FakeSearchClient _danbooruSearch = new(AutoTagProvider.Danbooru);
    private readonly FakeSearchClient _gelbooruSearch = new(AutoTagProvider.Gelbooru);
    private readonly FakeBooru _danbooru = new(AutoTagProvider.Danbooru);
    private readonly FakeBooru _gelbooru = new(AutoTagProvider.Gelbooru);

    [Fact]
    public async Task Tag_StopsSearchingAtTheFirstMatch()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        _gelbooruSearch.Links = [Link(AutoTagProvider.Gelbooru, 7)];

        var result = await TagAsync(db, postId);

        Assert.True(result.HasMatch);
        Assert.Equal((1, 1, 0, 0), SearchCalls);
        Assert.Equal(["gelbooru_tag"], await GetTagsAsync(db, postId));
        Assert.Contains(BooruPostUrl.For(AutoTagProvider.Gelbooru, 7), await db.PostSources.Select(s => s.Url).ToListAsync());

        await TagAsync(db, postId);
        Assert.Equal((1, 1, 0, 0), SearchCalls);
        Assert.Equal(1, _gelbooru.Calls);
    }

    [Fact]
    public async Task Tag_OneSearchFindingBothBoorus_KeepsTheBestMatchOfEach()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        _sauceNao.Links =
        [
            new("https://pixiv.example/1", 95m),
            Link(AutoTagProvider.Danbooru, 1, 80m),
            Link(AutoTagProvider.Danbooru, 2, 95m),
            Link(AutoTagProvider.Gelbooru, 3, 95m),
        ];

        await TagAsync(db, postId);

        Assert.Equal([2L, 3L], await db.PostBooruMatches.OrderBy(m => m.Booru).Select(m => m.ExternalPostId).ToListAsync());
        Assert.Equal(["danbooru_tag", "gelbooru_tag"], await GetTagsAsync(db, postId));
        Assert.Contains("https://pixiv.example/1", await db.PostSources.Select(s => s.Url).ToListAsync());
    }

    [Fact]
    public async Task Tag_RefreshThatFindsNothing_KeepsTags()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        await AddTagAsync(db, postId, "kept", PostTagSource.Danbooru);

        var result = await TagAsync(db, postId, refresh: true);

        Assert.False(result.HasMatch);
        Assert.Equal((1, 1, 1, 1), SearchCalls);
        Assert.Equal(["kept"], await GetTagsAsync(db, postId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tag_DisablingTheProviderThatFoundTheMatch_KeepsMatchAndTags(bool refresh)
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        _iqdb.Links = [Link(AutoTagProvider.Danbooru, 1)];
        await TagAsync(db, postId);

        await DisableAsync(db, AutoTagProvider.Iqdb);
        await TagAsync(db, postId, refresh);

        Assert.Equal(1L, (await db.PostBooruMatches.SingleAsync()).ExternalPostId);
        Assert.Equal(["danbooru_tag"], await GetTagsAsync(db, postId));
        Assert.Equal((1, 1, 1, 1), SearchCalls);
    }

    [Fact]
    public async Task Tag_ReenabledProvider_IsAskedAboutUnmatchedPosts()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        await DisableAsync(db, AutoTagProvider.Iqdb);
        await TagAsync(db, postId);
        Assert.Equal((1, 1, 1, 0), SearchCalls);

        await db.AutoTagDiscoverySettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.IqdbEnabled, true));
        await TagAsync(db, postId);

        Assert.Equal((1, 1, 1, 1), SearchCalls);
    }

    [Fact]
    public async Task Tag_FailedFetch_KeepsTagsAndIsRetried()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        _danbooruSearch.Links = [Link(AutoTagProvider.Danbooru, 1)];
        await TagAsync(db, postId);

        _danbooru.Failure = new ExternalProviderException(AutoTagProvider.Danbooru, "HTTP 502");
        Assert.NotNull((await TagAsync(db, postId, refresh: true)).Failure);

        var match = await db.PostBooruMatches.AsNoTracking().SingleAsync();
        Assert.Equal(BooruMatchStatus.Failed, match.Status);
        Assert.NotNull(match.RetryAtUtc);
        Assert.Equal(["danbooru_tag"], await GetTagsAsync(db, postId));

        _danbooru.Failure = null;
        await db.PostBooruMatches.ExecuteUpdateAsync(s => s.SetProperty(m => m.RetryAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        await TagAsync(db, postId);
        Assert.Equal(BooruMatchStatus.Fetched, (await db.PostBooruMatches.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task Tag_BooruPostGone_KeepsTagsAndIsNotAskedAgain()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        await AddTagAsync(db, postId, "kept", PostTagSource.Danbooru);
        _danbooruSearch.Links = [Link(AutoTagProvider.Danbooru, 1)];
        _danbooru.IsGone = true;

        await TagAsync(db, postId);
        await TagAsync(db, postId);

        Assert.Equal(1, _danbooru.Calls);
        Assert.Equal(BooruMatchStatus.Gone, (await db.PostBooruMatches.SingleAsync()).Status);
        Assert.Equal(["kept"], await GetTagsAsync(db, postId));
    }

    [Theory]
    [MemberData(nameof(RetryableFailures))]
    public async Task Tag_FailedSearch_WaitsInsteadOfAskingTheNextProvider(Exception failure)
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        _danbooruSearch.Failure = failure;

        await TagAsync(db, postId);
        await TagAsync(db, postId);

        Assert.Equal((1, 0, 0, 0), SearchCalls);
        var search = await db.PostBooruSearches.SingleAsync();
        Assert.Equal(BooruSearchOutcome.Failed, search.Outcome);
        Assert.NotNull(search.RetryAtUtc);
    }

    [Fact]
    public async Task Tag_RejectedImage_MovesOnAndIsNotRetried()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        _sauceNao.Failure = new ExternalProviderException(AutoTagProvider.SauceNao, "Image too small.", rejectsImage: true);

        Assert.Null((await TagAsync(db, postId)).Failure);
        await TagAsync(db, postId);

        Assert.Equal((1, 1, 1, 1), SearchCalls);
    }

    [Fact]
    public async Task Tag_UnavailableProvider_WaitsWithoutRecordingAnything()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);

        var result = ResultAssert.Success(await CreateService(db).TagAsync(postId, unavailableProviders: new HashSet<AutoTagProvider> { AutoTagProvider.SauceNao }));

        Assert.True(result.IsPostponed);
        Assert.Equal((1, 1, 0, 0), SearchCalls);
        Assert.Equal(2, await db.PostBooruSearches.CountAsync());
    }

    [Fact]
    public async Task Tag_PassesOnSauceNaoPrivacyMode()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        await db.AutoTagDiscoverySettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.SauceNaoPrivacyMode, true));

        await TagAsync(db, postId);

        Assert.True(_sauceNao.LastContext!.SauceNaoPrivacyMode);
    }

    [Fact]
    public async Task Tag_ChangedContent_IsSearchedForAgain()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        await TagAsync(db, postId);

        await db.Posts.ExecuteUpdateAsync(s => s.SetProperty(p => p.ContentHash, "changed"));
        await TagAsync(db, postId);

        Assert.Equal((2, 2, 2, 2), SearchCalls);
    }

    [Fact]
    public async Task RejectMatch_TakesBackWhatItAdded_AndIsNotFoundAgain()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        await AddTagAsync(db, postId, "manual", PostTagSource.Manual);
        _sauceNao.Links = [Link(AutoTagProvider.Danbooru, 1, 95m), Link(AutoTagProvider.Danbooru, 2, 90m)];
        _danbooru.Rating = PostRating.Explicit;
        await TagAsync(db, postId);

        db.ChangeTracker.Clear();
        ResultAssert.Success(await CreateService(db).RejectMatchAsync(postId, AutoTagProvider.Danbooru));

        Assert.Equal(["manual"], await GetTagsAsync(db, postId));
        Assert.Null((await db.Posts.AsNoTracking().SingleAsync()).Rating);
        Assert.DoesNotContain(BooruPostUrl.For(AutoTagProvider.Danbooru, 1), await db.PostSources.Select(s => s.Url).ToListAsync());

        await TagAsync(db, postId);

        Assert.Equal(2, _sauceNao.Calls);
        Assert.Equal(2L, (await db.PostBooruMatches.SingleAsync(m => m.Status != BooruMatchStatus.Rejected)).ExternalPostId);
        Assert.DoesNotContain(BooruPostUrl.For(AutoTagProvider.Danbooru, 1), await db.PostSources.Select(s => s.Url).ToListAsync());
    }

    [Fact]
    public async Task RejectMatch_FallsBackToTheOtherBoorusRating()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db);
        _sauceNao.Links = [Link(AutoTagProvider.Danbooru, 1), Link(AutoTagProvider.Gelbooru, 2)];
        _danbooru.Rating = PostRating.Sensitive;
        _gelbooru.Rating = PostRating.Questionable;
        await TagAsync(db, postId);
        Assert.Equal(PostRating.Sensitive, (await db.Posts.AsNoTracking().SingleAsync()).Rating);

        db.ChangeTracker.Clear();
        ResultAssert.Success(await CreateService(db).RejectMatchAsync(postId, AutoTagProvider.Danbooru));

        var post = await db.Posts.AsNoTracking().SingleAsync();
        Assert.Equal((PostRating.Questionable, PostRatingSource.Gelbooru), (post.Rating, post.RatingSource));
        Assert.Contains(await db.PostBooruSearches.ToListAsync(), search => search.Provider == AutoTagProvider.SauceNao);
    }

    [Fact]
    public async Task Tag_Video_IsSearchedForByATemporaryFrame()
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db, "a.mp4", "video/mp4");

        await TagAsync(db, postId);

        Assert.Equal("image/png", _sauceNao.LastContext!.ContentType);
        Assert.Equal("frame", _sauceNao.LastFileContent);
        Assert.Equal(_danbooruSearch.LastContext!.FilePath, _sauceNao.LastContext.FilePath);
        Assert.False(File.Exists(_sauceNao.LastContext.FilePath));
    }

    [Theory]
    [InlineData("a.mp4", "video/mp4", "https://cdn.example/b.jpg", null)]
    [InlineData("a.mp4", "video/mp4", null, null)]
    [InlineData("a.mp4", "video/mp4", "https://cdn.example/b.webm?download=1", 4000)]
    [InlineData("a.png", "image/png", "https://cdn.example/b.jpg", 4000)]
    public async Task Tag_KeepsBooruFileSizeOnlyWhenItCanReplaceThePost(string fileName, string contentType, string? booruFileUrl, int? expectedWidth)
    {
        await using var db = await CreateContextAsync();
        var postId = await SeedPostAsync(db, fileName, contentType);
        _danbooruSearch.Links = [Link(AutoTagProvider.Danbooru, 1)];
        _danbooru.FileUrl = booruFileUrl;

        await TagAsync(db, postId);

        var match = await db.PostBooruMatches.SingleAsync();
        Assert.Equal(BooruMatchStatus.Fetched, match.Status);
        Assert.Equal(expectedWidth, match.FileWidth);
    }

    public static TheoryData<Exception> RetryableFailures() => new()
    {
        new ExternalProviderException(AutoTagProvider.Danbooru, "HTTP 502"),
        new System.Text.Json.JsonException("'<' is an invalid start of a value."),
        new InvalidOperationException("Unexpected bug."),
    };

    private (int Danbooru, int Gelbooru, int SauceNao, int Iqdb) SearchCalls
        => (_danbooruSearch.Calls, _gelbooruSearch.Calls, _sauceNao.Calls, _iqdb.Calls);

    private static DiscoveredUrlMatch Link(AutoTagProvider booru, long id, decimal score = 90m) => new(BooruPostUrl.For(booru, id), score);

    /// <summary>Runs with nothing tracked, like the job, which uses a new context for every post.</summary>
    private async Task<BooruTagResult> TagAsync(DamebooruDbContext db, int postId, bool refresh = false)
    {
        db.ChangeTracker.Clear();
        return ResultAssert.Success(await CreateService(db).TagAsync(postId, refresh));
    }

    private BooruTaggingService CreateService(DamebooruDbContext db)
        => new(
            db,
            [_sauceNao, _iqdb, _danbooruSearch, _gelbooruSearch],
            [_danbooru, _gelbooru],
            new AutoTagDiscoverySettingsService(db),
            new StubMediaFileProcessor(),
            NullLogger<BooruTaggingService>.Instance);

    private static Task DisableAsync(DamebooruDbContext db, AutoTagProvider provider)
        => provider == AutoTagProvider.Iqdb
            ? db.AutoTagDiscoverySettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.IqdbEnabled, false))
            : throw new NotSupportedException();

    private static async Task AddTagAsync(DamebooruDbContext db, int postId, string name, PostTagSource source)
    {
        db.PostTags.Add(new PostTag { PostId = postId, Tag = new Tag { Name = name }, Source = source });
        await db.SaveChangesAsync();
    }

    private static Task<List<string>> GetTagsAsync(DamebooruDbContext db, int postId)
        => db.PostTags.Where(pt => pt.PostId == postId).Select(pt => pt.Tag.Name).OrderBy(name => name).ToListAsync();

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

    private sealed class FakeSearchClient(AutoTagProvider provider) : IExternalPostDiscoveryClient
    {
        public Exception? Failure { get; set; }
        public DiscoveredUrlMatch[] Links { get; set; } = [];
        public int Calls { get; private set; }
        public PostDiscoveryContext? LastContext { get; private set; }
        public string? LastFileContent { get; private set; }
        public AutoTagProvider Provider => provider;

        public Task<ExternalDiscoveryResult> DiscoverAsync(PostDiscoveryContext context, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastContext = context;
            LastFileContent = File.ReadAllText(context.FilePath);
            return Failure == null ? Task.FromResult(new ExternalDiscoveryResult(Links)) : throw Failure;
        }
    }

    private sealed class FakeBooru(AutoTagProvider provider) : IExternalPostMetadataClient
    {
        private readonly string _urlPrefix = BooruPostUrl.For(provider, 0)[..^1];

        public Exception? Failure { get; set; }
        public bool IsGone { get; set; }
        public PostRating? Rating { get; set; }
        public string? FileUrl { get; set; }
        public int Calls { get; private set; }
        public AutoTagProvider Provider => provider;

        public ExternalPostReference? TryParseReference(string url, decimal score)
            => url.StartsWith(_urlPrefix) ? new ExternalPostReference(provider, long.Parse(url[_urlPrefix.Length..]), score) : null;

        public Task<ExternalPostDetails?> GetPostDetailsAsync(long postId, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Failure != null)
            {
                throw Failure;
            }

            return Task.FromResult(IsGone
                ? null
                : new ExternalPostDetails(
                    provider,
                    postId,
                    BooruPostUrl.For(provider, postId),
                    [],
                    [new ExternalTagData($"{provider.ToString().ToLowerInvariant()}_tag", TagCategoryKind.General)],
                    Rating,
                    new ExternalPostFile(4000, 3000, null, FileUrl)));
        }

        public Task<HttpResponseMessage> GetFileAsync(string url, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
