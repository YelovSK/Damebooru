using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Jobs;
using Damebooru.Processing.Services;
using Damebooru.Processing.Services.AiTagging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Damebooru.Tests;

public sealed class AiTagPostsJobTests
{
    [Fact]
    public async Task ExecuteAsync_OverlapsTaggerCallsForPostsSharingANewTag()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var client = new OverlappingClient();
            var services = new ServiceCollection();
            services.AddDbContext<DamebooruDbContext>(options =>
                options.UseSqlite($"Data Source={Path.Combine(directory, "test.db")};Pooling=False"));
            services.AddSingleton(new DamebooruConfig { AiTagging = { Enabled = true, Parallelism = 2 } });
            services.AddSingleton<IAiTaggingClient>(client);
            services.AddScoped<PostReadService>();
            services.AddScoped<AiTaggingSettingsService>();
            services.AddScoped<AiTaggingService>();
            await using var provider = services.BuildServiceProvider();

            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
            await db.Database.MigrateAsync();
            var library = new Library { Name = "Library", Path = directory };
            for (var i = 0; i < 4; i++)
            {
                await File.WriteAllBytesAsync(Path.Combine(directory, $"{i}.png"), [1]);
                db.Posts.Add(new Post
                {
                    ImportDate = DateTime.UtcNow,
                    ContentHash = $"hash{i}",
                    ContentType = "image/png",
                    PostFiles = [new PostFile { Library = library, RelativePath = $"{i}.png" }],
                });
            }

            await db.SaveChangesAsync();

            var job = new AiTagPostsJob(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<AiTagPostsJob>.Instance);
            var summary = ResultAssert.Success(await job.ExecuteAsync(new JobContext()));

            Assert.StartsWith("Completed 4, failed 0, added 4 tags", summary);
            Assert.Equal(2, client.MaxInFlight);
            Assert.Equal(4, await db.PostTags.CountAsync(pt => pt.Tag.Name == "new_tag"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// Holds each call until a second one arrives, so both posts of a pair finish together.
    /// </summary>
    private sealed class OverlappingClient : IAiTaggingClient
    {
        private readonly Barrier _pair = new(2);
        private int _inFlight;

        public int MaxInFlight { get; private set; }

        public async Task<Result<AiTaggingResult>> TagAsync(
            Stream fileStream,
            string fileName,
            string? contentType,
            decimal threshold,
            decimal? minConfidence = null,
            int? topK = null,
            CancellationToken cancellationToken = default)
        {
            var inFlight = Interlocked.Increment(ref _inFlight);
            lock (_pair)
            {
                MaxInFlight = Math.Max(MaxInFlight, inFlight);
            }

            await Task.Run(() => _pair.SignalAndWait(TimeSpan.FromSeconds(5), cancellationToken), cancellationToken);
            Interlocked.Decrement(ref _inFlight);
            return new AiTaggingResult(
                "model",
                "cpu",
                threshold,
                0.01m,
                1,
                [new AiTagData("new_tag", 0.99m, TagCategoryKind.General, "general")],
                null);
        }
    }
}
