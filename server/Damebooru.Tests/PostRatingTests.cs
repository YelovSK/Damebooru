using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Damebooru.Processing.Services.AiTagging;
using Damebooru.Processing.Services.AutoTagging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Damebooru.Tests;

public sealed class PostRatingTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private DamebooruDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new DamebooruDbContext(new DbContextOptionsBuilder<DamebooruDbContext>().UseSqlite(_connection).Options);
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Theory]
    [InlineData(PostRatingSource.Ai, PostRatingSource.Danbooru, true)]
    [InlineData(PostRatingSource.Danbooru, PostRatingSource.Ai, false)]
    [InlineData(PostRatingSource.Danbooru, PostRatingSource.Gelbooru, false)]
    [InlineData(PostRatingSource.Gelbooru, PostRatingSource.Danbooru, true)]
    [InlineData(PostRatingSource.Manual, PostRatingSource.Danbooru, false)]
    [InlineData(PostRatingSource.Ai, PostRatingSource.Ai, true)]
    public void Apply_OnlyOverridesSourcesOfEqualOrLowerPriority(PostRatingSource current, PostRatingSource incoming, bool overrides)
    {
        var post = new Post { Rating = PostRating.General, RatingSource = current };

        PostRatings.Apply(post, PostRating.Explicit, incoming);

        Assert.Equal(overrides ? PostRating.Explicit : PostRating.General, post.Rating);
    }

    [Fact]
    public void Apply_MissingRating_ClearsOnlyWhatTheSameSourceSet()
    {
        var post = new Post { Rating = PostRating.Sensitive, RatingSource = PostRatingSource.Ai };

        PostRatings.Apply(post, null, PostRatingSource.Danbooru);
        Assert.Equal(PostRating.Sensitive, post.Rating);

        PostRatings.Apply(post, null, PostRatingSource.Ai);
        Assert.Null(post.Rating);
        Assert.Null(post.RatingSource);
    }

    [Theory]
    [InlineData("g", PostRating.General)]
    [InlineData("safe", PostRating.General)]
    [InlineData("Sensitive", PostRating.Sensitive)]
    [InlineData("q", PostRating.Questionable)]
    [InlineData("explicit", PostRating.Explicit)]
    [InlineData("bogus", null)]
    [InlineData(null, null)]
    public void Parse_ReadsBooruAndSidecarSpellings(string? value, PostRating? expected)
        => Assert.Equal(expected, PostRatings.Parse(value));

    [Fact]
    public async Task Search_FiltersByRating_WithNoneMeaningUnrated()
    {
        await _db.Database.MigrateAsync();
        var general = await AddPostAsync("g", PostRating.General);
        var explicitPost = await AddPostAsync("e", PostRating.Explicit);
        var unrated = await AddPostAsync("none", null);

        Assert.Equal([general.Id, unrated.Id], await SearchAsync("rating:general,none"));
        Assert.Equal([general.Id, unrated.Id], await SearchAsync("-rating:e"));
        Assert.Equal([explicitPost.Id], await SearchAsync("rating:explicit"));
    }

    [Fact]
    public async Task ApplyScan_PrefersDanbooruOverGelbooru()
    {
        await _db.Database.MigrateAsync();
        var post = await AddPostAsync("p", PostRating.General, PostRatingSource.Ai);
        _db.PostAutoTagScans.Add(new PostAutoTagScan
        {
            PostId = post.Id,
            ContentHash = post.ContentHash,
            Status = AutoTagScanStatus.Completed,
            Steps =
            [
                new PostAutoTagScanStep { Provider = AutoTagProvider.Danbooru, Kind = AutoTagScanStepKind.Metadata, Status = AutoTagScanStepStatus.Succeeded, Rating = PostRating.Sensitive },
                new PostAutoTagScanStep { Provider = AutoTagProvider.Gelbooru, Kind = AutoTagScanStepKind.Metadata, Status = AutoTagScanStepStatus.Succeeded, Rating = PostRating.Questionable },
            ],
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        ResultAssert.Success(await new AutoTagApplyService(_db).ApplyScanAsync(post.Id));

        var rated = await _db.Posts.AsNoTracking().SingleAsync(p => p.Id == post.Id);
        Assert.Equal((PostRating.Sensitive, PostRatingSource.Danbooru), (rated.Rating, rated.RatingSource));
    }

    [Fact]
    public async Task Predict_RatesThePost_WithoutAddingRatingTags()
    {
        await _db.Database.MigrateAsync();
        var libraryPath = Directory.CreateTempSubdirectory().FullName;
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(libraryPath, "a.png"), [1]);
            var library = new Library { Name = "Library", Path = libraryPath };
            _db.Libraries.Add(library);
            var post = new Post
            {
                ImportDate = DateTime.UtcNow,
                ContentHash = "hash",
                ContentType = "image/png",
                PostFiles = [new PostFile { Library = library, RelativePath = "a.png" }],
            };
            _db.Posts.Add(post);
            await _db.SaveChangesAsync();
            _db.ChangeTracker.Clear();

            var client = new AiTaggingServiceTests.FakeAiTaggingClient { Tags = [], Rating = PostRating.Questionable };
            var service = new AiTaggingService(
                _db, new DamebooruConfig { AiTagging = { Enabled = true } }, client, new PostReadService(_db), new AiTaggingSettingsService(_db));

            ResultAssert.Success(await service.ApplyAsync(post.Id));

            var rated = await _db.Posts.AsNoTracking().SingleAsync(p => p.Id == post.Id);
            Assert.Equal((PostRating.Questionable, PostRatingSource.Ai), (rated.Rating, rated.RatingSource));
            Assert.False(await _db.PostTags.AnyAsync());
        }
        finally
        {
            Directory.Delete(libraryPath, recursive: true);
        }
    }

    [Fact]
    public async Task Migration_TurnsAppliedAiRatingTagsIntoRatings()
    {
        var migrator = _db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261219132442_AddTagAliases");
        await _db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO Libraries (Id, Name, Path, Kind, ScanInterval) VALUES (1, 'Lib', '/lib', 0, '01:00:00');
            INSERT INTO Posts (Id, ContentHash, SizeBytes, ContentType, ImportDate, FileModifiedDate, IsFavorite)
                VALUES (1, 'a', 1, 'image/png', '2026-01-01', '2026-01-01', 0), (2, 'b', 1, 'image/png', '2026-01-01', '2026-01-01', 0);
            INSERT INTO Tags (Id, Name, Category, PostCount) VALUES (1, 'rating_general', 0, 0), (2, 'rating_q', 0, 0), (3, 'rem', 2, 0);
            INSERT INTO PostTags (PostId, TagId, Source) VALUES (1, 1, 2), (1, 2, 2), (1, 3, 2), (2, 3, 2);
            """);

        await migrator.MigrateAsync();

        var posts = await _db.Posts.AsNoTracking().OrderBy(p => p.Id).Select(p => new { p.Rating, p.RatingSource }).ToListAsync();
        Assert.Equal(new { Rating = (PostRating?)PostRating.Questionable, RatingSource = (PostRatingSource?)PostRatingSource.Ai }, posts[0]);
        Assert.Equal(new { Rating = (PostRating?)null, RatingSource = (PostRatingSource?)null }, posts[1]);
        Assert.Equal(["rem"], await _db.Tags.Select(t => t.Name).ToListAsync());
    }

    [Fact]
    public async Task SetRating_IsManual_AndClearingLetsOtherSourcesRateAgain()
    {
        await _db.Database.MigrateAsync();
        var post = await AddPostAsync("p", PostRating.General, PostRatingSource.Danbooru);
        var service = new PostWriteService(_db);

        ResultAssert.Success(await service.SetRatingAsync(post.Id, PostRating.Explicit));
        Assert.Equal((PostRating.Explicit, PostRatingSource.Manual), (post.Rating, post.RatingSource));

        ResultAssert.Success(await service.SetRatingAsync(post.Id, null));
        Assert.Equal(((PostRating?)null, (PostRatingSource?)null), (post.Rating, post.RatingSource));

        ResultAssert.Success(await service.SetRatingAsync(post.Id, PostRating.General, PostRatingSource.Danbooru));
        Assert.Equal((PostRating.General, PostRatingSource.Danbooru), (post.Rating, post.RatingSource));
    }

    private async Task<Post> AddPostAsync(string hash, PostRating? rating, PostRatingSource? source = null)
    {
        var library = await _db.Libraries.FirstOrDefaultAsync() ?? new Library { Name = "Lib", Path = "/lib" };
        var post = new Post
        {
            ContentHash = hash,
            ContentType = "image/png",
            ImportDate = DateTime.UtcNow,
            FileModifiedDate = DateTime.UtcNow,
            Rating = rating,
            RatingSource = rating == null ? null : source ?? PostRatingSource.Manual,
            PostFiles = [new PostFile { Library = library, RelativePath = hash + ".png" }],
        };
        _db.Posts.Add(post);
        await _db.SaveChangesAsync();
        return post;
    }

    private async Task<List<int>> SearchAsync(string query)
    {
        var result = ResultAssert.Success(await new PostReadService(_db).GetPostsAsync(query + " sort:id", 0, 10, CancellationToken.None));
        return result.Items.Select(p => p.Id).ToList();
    }
}
