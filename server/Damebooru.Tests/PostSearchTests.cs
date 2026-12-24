using Damebooru.Core.Entities;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Tests;

public sealed class PostSearchTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private DamebooruDbContext _db = null!;
    private Library _library = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new DamebooruDbContext(new DbContextOptionsBuilder<DamebooruDbContext>().UseSqlite(_connection).Options);
        await _db.Database.MigrateAsync();
        _library = new Library { Name = "Lib", Path = "/lib" };
        _db.Libraries.Add(_library);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Wildcards_MatchTagNamesLiterallyApartFromTheStar()
    {
        var rem = await AddPostAsync("rem", tags: ["rem_(re_zero)"]);
        var emilia = await AddPostAsync("emilia", tags: ["emilia_(re_zero)"]);
        var other = await AddPostAsync("other", tags: ["rem_(rexzero)"]);

        Assert.Equal([rem.Id, emilia.Id], await SearchAsync("*_(re_zero)"));
        Assert.Equal([other.Id], await SearchAsync("-*_(re_zero)"));
        Assert.Empty(await SearchAsync("nothing*"));
    }

    [Fact]
    public async Task TildeTags_MatchAnyOfThem_AlongsideRequiredTags()
    {
        var rem = await AddPostAsync("rem", tags: ["rem", "maid"]);
        var ram = await AddPostAsync("ram", tags: ["ram", "maid"]);
        await AddPostAsync("both-no-maid", tags: ["rem", "ram"]);
        await AddPostAsync("neither", tags: ["maid"]);

        Assert.Equal([rem.Id, ram.Id], await SearchAsync("~rem ~ram maid"));
        Assert.Equal([rem.Id], await SearchAsync("~rem ~missing maid"));
        Assert.Empty(await SearchAsync("~missing ~gone"));
    }

    [Fact]
    public async Task Wildcards_WorkInRequiredExcludedAndAnyOfTerms()
    {
        var both = await AddPostAsync("both", tags: ["blue_eyes", "blue_hair"]);
        var hair = await AddPostAsync("hair", tags: ["blue_hair", "hat"]);
        var cat = await AddPostAsync("cat", tags: ["cat", "hat"]);
        var untagged = await AddPostAsync("untagged");

        Assert.Equal([both.Id, hair.Id], await SearchAsync("blue_*"));
        Assert.Equal([cat.Id, untagged.Id], await SearchAsync("-blue_*"));
        Assert.Equal([both.Id, hair.Id, cat.Id], await SearchAsync("~blue_* ~cat"));
        Assert.Equal([hair.Id, cat.Id], await SearchAsync("~blue_* ~cat hat"));
        Assert.Equal([hair.Id], await SearchAsync("blue_* -*_eyes"));
    }

    [Fact]
    public async Task Ranges_FilterDimensionsRatioSizeAndDates()
    {
        var wide = await AddPostAsync("wide", width: 1920, height: 1080, size: 3 * 1024 * 1024, fileDate: new DateTime(2023, 6, 1));
        var square = await AddPostAsync("square", width: 1000, height: 1000, size: 500 * 1024, fileDate: new DateTime(2024, 2, 1));
        var tall = await AddPostAsync("tall", width: 800, height: 1600, size: 1024, fileDate: new DateTime(2024, 12, 31, 23, 0, 0));
        var unknown = await AddPostAsync("unknown", width: null, height: null, size: 10, fileDate: new DateTime(2025, 1, 1));

        Assert.Equal([wide.Id], await SearchAsync("width:>=1920"));
        Assert.Equal([wide.Id], await SearchAsync("ratio:>1"));
        Assert.Equal([wide.Id], await SearchAsync("ratio:16:9"));
        Assert.Equal([square.Id], await SearchAsync("ratio:1"));
        Assert.Equal([tall.Id], await SearchAsync("ratio:<1"));
        Assert.Equal([wide.Id, square.Id], await SearchAsync("size:>=500kb"));
        Assert.Equal([square.Id, tall.Id], await SearchAsync("date:2024"));
        Assert.Equal([wide.Id, square.Id, tall.Id], await SearchAsync("date:..2024"));
        Assert.Equal([unknown.Id], await SearchAsync("date:>2024"));
    }

    [Fact]
    public async Task Sources_FilterByUrlTextOrAbsence()
    {
        var pixiv = await AddPostAsync("pixiv", sources: ["https://www.pixiv.net/artworks/1"]);
        var twitter = await AddPostAsync("twitter", sources: ["https://x.com/a/status/2"]);
        var none = await AddPostAsync("none");

        Assert.Equal([none.Id], await SearchAsync("source:none"));
        Assert.Equal([pixiv.Id, twitter.Id], await SearchAsync("-source:none"));
        Assert.Equal([pixiv.Id], await SearchAsync("source:pixiv"));
        Assert.Equal([twitter.Id, none.Id], await SearchAsync("-source:pixiv"));
    }

    [Fact]
    public async Task RandomSort_IsStableForASeed_AndNavigationFollowsIt()
    {
        var ids = new List<int>();
        for (var i = 0; i < 30; i++)
        {
            ids.Add((await AddPostAsync("p" + i)).Id);
        }

        var service = new PostReadService(_db);
        var first = await SearchOrderAsync(service, "sort:random:7");
        var again = await SearchOrderAsync(service, "sort:random:7");
        var other = await SearchOrderAsync(service, "sort:random:8");

        Assert.Equal(first, again);
        Assert.Equal(ids.Order(), first.Order());
        Assert.NotEqual(ids, first);
        Assert.NotEqual(first, other);

        var anchor = first[10];
        var around = ResultAssert.Success(await service.GetPostsAroundAsync(anchor, "sort:random:7", 3, null, null, CancellationToken.None));
        Assert.Equal(first[7..14], around.Items.Select(item => item.Post.Id));
    }

    [Fact]
    public async Task BetterCopy_MatchesPostsWhereABooruFileHasMorePixels()
    {
        var upgradable = await AddPostAsync("small", width: 1000, height: 1000);
        var identical = await AddPostAsync("same", width: 1000, height: 1000);
        var unmeasured = await AddPostAsync("unmeasured", width: null, height: null);
        await AddPostAsync("unscanned");
        AddBooruFile(upgradable, AutoTagProvider.Gelbooru, 7, 1500, 1500, sizeBytes: null);
        AddBooruFile(upgradable, AutoTagProvider.Danbooru, 8, 2000, 3000, sizeBytes: 4_000_000);
        AddBooruFile(identical, AutoTagProvider.Danbooru, 9, 1000, 1000, sizeBytes: 100);
        AddBooruFile(unmeasured, AutoTagProvider.Danbooru, 10, 2000, 2000, sizeBytes: 100);
        await _db.SaveChangesAsync();

        Assert.Equal([upgradable.Id], await SearchAsync("better-copy:true"));
        Assert.Equal(3, (await SearchAsync("-better-copy:true")).Count);

        var post = ResultAssert.Success(await new PostReadService(_db).GetPostAsync(upgradable.Id, CancellationToken.None));
        Assert.Equal(
            [(AutoTagProvider.Danbooru, "https://danbooru.donmai.us/posts/8", 2000, 3000, (long?)4_000_000), (AutoTagProvider.Gelbooru, "https://gelbooru.com/7", 1500, 1500, null)],
            post.BetterCopies.Select(copy => (copy.Provider, copy.Url, copy.Width, copy.Height, copy.SizeBytes)));
        Assert.Empty(ResultAssert.Success(await new PostReadService(_db).GetPostAsync(identical.Id, CancellationToken.None)).BetterCopies);
    }

    private void AddBooruFile(Post post, AutoTagProvider provider, long externalPostId, int width, int height, long? sizeBytes)
    {
        var scan = _db.PostAutoTagScans.Local.FirstOrDefault(s => s.PostId == post.Id);
        if (scan == null)
        {
            scan = new PostAutoTagScan { PostId = post.Id, ContentHash = post.ContentHash, Status = AutoTagScanStatus.Completed };
            _db.PostAutoTagScans.Add(scan);
        }

        var url = provider == AutoTagProvider.Danbooru ? $"https://danbooru.donmai.us/posts/{externalPostId}" : $"https://gelbooru.com/{externalPostId}";
        scan.Candidates.Add(new PostAutoTagScanCandidate { DiscoveryProvider = AutoTagProvider.SauceNao, Provider = provider, ExternalPostId = externalPostId, Similarity = 95, CanonicalUrl = url });
        scan.Steps.Add(new PostAutoTagScanStep
        {
            Provider = provider,
            Kind = AutoTagScanStepKind.Metadata,
            Status = AutoTagScanStepStatus.Succeeded,
            ExternalPostId = externalPostId,
            FileWidth = width,
            FileHeight = height,
            FileSizeBytes = sizeBytes,
        });
    }

    private static async Task<List<int>> SearchOrderAsync(PostReadService service, string query)
        => ResultAssert.Success(await service.GetPostsAsync(query, 0, 100, CancellationToken.None)).Items.Select(p => p.Id).ToList();

    private async Task<Post> AddPostAsync(
        string hash,
        string[]? tags = null,
        int? width = 100,
        int? height = 100,
        long size = 100,
        DateTime? fileDate = null,
        string[]? sources = null)
    {
        var post = new Post
        {
            ContentHash = hash,
            ContentType = "image/png",
            Width = width,
            Height = height,
            SizeBytes = size,
            ImportDate = DateTime.UtcNow,
            PostFiles = [new PostFile { Library = _library, RelativePath = hash + ".png", FileModifiedDate = fileDate ?? DateTime.UtcNow }],
            Sources = (sources ?? []).Select((url, i) => new PostSource { Url = url, Order = i }).ToList(),
        };

        foreach (var name in tags ?? [])
        {
            var tag = await _db.Tags.FirstOrDefaultAsync(t => t.Name == name) ?? _db.Tags.Local.FirstOrDefault(t => t.Name == name) ?? new Tag { Name = name };
            post.PostTags.Add(new PostTag { Tag = tag, Source = PostTagSource.Manual });
        }

        _db.Posts.Add(post);
        await _db.SaveChangesAsync();
        return post;
    }

    private async Task<List<int>> SearchAsync(string query)
    {
        var result = ResultAssert.Success(await new PostReadService(_db).GetPostsAsync(query + " sort:id", 0, 100, CancellationToken.None));
        return result.Items.Select(p => p.Id).ToList();
    }
}
