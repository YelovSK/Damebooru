using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Jobs;
using Damebooru.Processing.Services.AutoTagging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Damebooru.Tests;

public sealed class AutoTagPostsJobTests : IAsyncLifetime
{
    private readonly string _libraryPath = Directory.CreateTempSubdirectory("damebooru-autotag-job-").FullName;
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly FakeSearch _danbooru = new(AutoTagProvider.Danbooru);
    private readonly FakeSearch _sauceNao = new(AutoTagProvider.SauceNao);
    private ServiceProvider _services = null!;
    private DamebooruDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _services = new ServiceCollection()
            .AddLogging()
            .AddDbContext<DamebooruDbContext>(options => options.UseSqlite(_connection))
            .AddSingleton(new DamebooruConfig
            {
                ExternalApis =
                {
                    SauceNao = { ApiKey = "key" },
                    Danbooru = { Username = "user", ApiKey = "key" },
                    Gelbooru = { UserId = "user", ApiKey = "key" },
                },
            })
            .AddSingleton<IExternalPostDiscoveryClient>(_danbooru)
            .AddSingleton<IExternalPostDiscoveryClient>(_sauceNao)
            .AddSingleton<IMediaFileProcessor, StubMediaFileProcessor>()
            .AddScoped<AutoTagConfigurationValidator>()
            .AddScoped<AutoTagDiscoverySettingsService>()
            .AddScoped<BooruTaggingService>()
            .AddTransient<AutoTagPostsJob>()
            .BuildServiceProvider();
        _db = _services.GetRequiredService<DamebooruDbContext>();
        await _db.Database.MigrateAsync();
        await _db.AutoTagDiscoverySettings.ExecuteUpdateAsync(s => s
            .SetProperty(x => x.GelbooruEnabled, false)
            .SetProperty(x => x.IqdbEnabled, false));

        var library = new Library { Name = "Library", Path = _libraryPath };
        _db.Libraries.Add(library);
        await _db.SaveChangesAsync();
        for (var id = 1; id <= 3; id++)
        {
            await File.WriteAllTextAsync(Path.Combine(_libraryPath, $"{id}.png"), id.ToString());
            _db.Posts.Add(new Post
            {
                Id = id,
                ContentHash = $"hash-{id}",
                ContentType = "image/png",
                PostFiles = [new PostFile { LibraryId = library.Id, RelativePath = $"{id}.png" }],
            });
        }

        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _connection.DisposeAsync();
        Directory.Delete(_libraryPath, recursive: true);
    }

    [Fact]
    public async Task Execute_Missing_LeavesOutFinishedPosts()
    {
        AddSearch(1, AutoTagProvider.Danbooru);
        AddSearch(1, AutoTagProvider.SauceNao);
        _db.PostBooruMatches.Add(new PostBooruMatch
        {
            PostId = 2, Booru = AutoTagProvider.Danbooru, ExternalPostId = 5, FoundBy = AutoTagProvider.Iqdb, Status = BooruMatchStatus.Fetched,
        });
        await _db.SaveChangesAsync();

        await RunAsync(JobMode.Missing);

        Assert.Equal([3], _danbooru.PostIds);
        Assert.Equal([3], _sauceNao.PostIds);
        Assert.Equal("No posts require auto-tagging.", await RunAsync(JobMode.Missing));
    }

    [Fact]
    public async Task Execute_ProviderReachesItsLimit_KeepsAskingTheOthers()
    {
        _sauceNao.Failure = new ExternalProviderException(AutoTagProvider.SauceNao, "Daily limit reached.", retryAfter: TimeSpan.FromDays(1), stopCurrentRun: true);

        var summary = await RunAsync(JobMode.Missing);

        Assert.Equal([1, 2, 3], _danbooru.PostIds);
        Assert.Equal([1], _sauceNao.PostIds);
        Assert.StartsWith("Matched 0, no match 0, failed 1,", summary);
        Assert.EndsWith("Stopped asking SauceNao (Daily limit reached). Posts left waiting: 2.", summary);
    }

    [Fact]
    public async Task Execute_All_SearchesForTheLongestUnsearchedPostsFirst()
    {
        await _db.AutoTagDiscoverySettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.DanbooruEnabled, false));
        AddSearch(1, AutoTagProvider.SauceNao, daysAgo: 1);
        AddSearch(2, AutoTagProvider.SauceNao, daysAgo: 9);
        AddSearch(3, AutoTagProvider.SauceNao, daysAgo: 5);
        await _db.SaveChangesAsync();

        await RunAsync(JobMode.All);

        Assert.Equal([2, 3, 1], _sauceNao.PostIds);
    }

    [Fact]
    public async Task Execute_All_PutsPostsCutOffByALimitFirst()
    {
        for (var id = 1; id <= 3; id++)
        {
            AddSearch(id, AutoTagProvider.Danbooru, daysAgo: id);
        }

        AddSearch(1, AutoTagProvider.SauceNao, daysAgo: 4);
        AddSearch(3, AutoTagProvider.SauceNao, daysAgo: 5);
        await _db.SaveChangesAsync();

        await RunAsync(JobMode.All);

        Assert.Equal([2, 3, 1], _sauceNao.PostIds);
    }

    private void AddSearch(int postId, AutoTagProvider provider, int daysAgo = 0)
        => _db.PostBooruSearches.Add(new PostBooruSearch
        {
            PostId = postId,
            Provider = provider,
            ContentHash = $"hash-{postId}",
            SearchedAtUtc = DateTime.UtcNow.AddDays(-daysAgo),
        });

    private async Task<string> RunAsync(JobMode mode)
        => ResultAssert.Success(await _services.GetRequiredService<AutoTagPostsJob>().ExecuteAsync(new JobContext { Mode = mode }));

    private sealed class FakeSearch(AutoTagProvider provider) : IExternalPostDiscoveryClient
    {
        public Exception? Failure { get; set; }
        public List<int> PostIds { get; } = [];
        public AutoTagProvider Provider => provider;

        public Task<ExternalDiscoveryResult> DiscoverAsync(PostDiscoveryContext context, CancellationToken cancellationToken = default)
        {
            PostIds.Add(context.PostId);
            return Failure == null ? Task.FromResult(new ExternalDiscoveryResult([])) : throw Failure;
        }
    }
}
