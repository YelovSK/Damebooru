using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Infrastructure;
using Damebooru.Processing.Jobs;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Damebooru.Tests;

public class CleanupInvalidExclusionsJobTests
{
    [Fact]
    public async Task ExecuteAsync_KeepsExclusionsOfUnavailableLibraries()
    {
        var root = Path.Combine(Path.GetTempPath(), $"damebooru-exclusions-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "available"));
        Directory.CreateDirectory(Path.Combine(root, "empty"));
        var keptFile = Path.Combine(root, "available", "kept.png");
        await File.WriteAllTextAsync(keptFile, "kept");

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        try
        {
            var services = new ServiceCollection();
            services.AddDbContext<DamebooruDbContext>(options => options.UseSqlite(connection));
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
            await db.Database.EnsureCreatedAsync();

            var hasher = new ContentHasher();
            var available = new Library { Name = "Available", Path = Path.Combine(root, "available") };
            db.ExcludedFiles.AddRange(
                new ExcludedFile { Library = available, RelativePath = "kept.png", ContentHash = await hasher.ComputeContentHashAsync(keptFile) },
                new ExcludedFile { Library = available, RelativePath = "deleted.png", ContentHash = "hash" },
                new ExcludedFile
                {
                    Library = new Library { Name = "Empty", Path = Path.Combine(root, "empty") },
                    RelativePath = "in-empty.png",
                    ContentHash = "hash",
                },
                new ExcludedFile
                {
                    Library = new Library { Name = "Missing", Path = Path.Combine(root, "missing") },
                    RelativePath = "in-missing.png",
                    ContentHash = "hash",
                });
            await db.SaveChangesAsync();

            var job = new CleanupInvalidExclusionsJob(
                provider.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<CleanupInvalidExclusionsJob>.Instance,
                hasher,
                new TestHostEnvironment(root));
            await job.ExecuteAsync(new JobContext { CancellationToken = CancellationToken.None });

            var remaining = await db.ExcludedFiles.AsNoTracking().Select(e => e.RelativePath).Order().ToListAsync();
            Assert.Equal(["in-empty.png", "in-missing.png", "kept.png"], remaining);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
