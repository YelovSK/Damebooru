using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Jobs;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Damebooru.Tests;

public class CleanupUnusedTagsJobTests
{
    [Fact]
    public async Task ExecuteAsync_RemovesOnlyUnusedTagsWithoutAliasesOrImplications()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<DamebooruDbContext>(options => options.UseSqlite(connection));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
        await db.Database.EnsureCreatedAsync();

        db.PostTags.Add(new PostTag
        {
            Post = new Post { ContentHash = "hash" },
            Tag = new Tag { Name = "used" },
            Source = PostTagSource.Manual,
        });
        db.Tags.Add(new Tag { Name = "unused" });
        db.TagAliases.Add(new TagAlias { Name = "alias", TargetTag = new Tag { Name = "aliased" } });
        db.TagImplications.Add(new TagImplication
        {
            Tag = new Tag { Name = "implying" },
            ImpliedTag = new Tag { Name = "implied" },
        });
        await db.SaveChangesAsync();

        var job = new CleanupUnusedTagsJob(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<CleanupUnusedTagsJob>.Instance);
        await job.ExecuteAsync(new JobContext { CancellationToken = CancellationToken.None });

        var remaining = await db.Tags.AsNoTracking().Select(tag => tag.Name).Order().ToListAsync();
        Assert.Equal(["aliased", "implied", "implying", "used"], remaining);
    }
}
