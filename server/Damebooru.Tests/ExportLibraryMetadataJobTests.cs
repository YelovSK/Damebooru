using System.Text.Json;
using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Jobs;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Damebooru.Tests;

public class ExportLibraryMetadataJobTests
{
    [Fact]
    public async Task ExecuteAsync_WritesTaggedFilesWithoutFolderTags()
    {
        var root = Path.Combine(Path.GetTempPath(), $"damebooru-export-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        try
        {
            var services = new ServiceCollection();
            services.AddDbContext<DamebooruDbContext>(options => options.UseSqlite(connection));
            await using var provider = services.BuildServiceProvider();

            await using (var setupScope = provider.CreateAsyncScope())
            {
                var db = setupScope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
                await db.Database.EnsureCreatedAsync();

                var library = new Library { Name = "Library", Path = root };
                var artist = new Tag { Name = "some_artist", Category = TagCategoryKind.Artist };
                var smile = new Tag { Name = "smile" };
                var folder = new Tag { Name = "folder_name" };
                db.AddRange(library, artist, smile, folder);
                await db.SaveChangesAsync();

                db.Posts.AddRange(
                    new Post
                    {
                        ContentHash = "tagged",
                        SizeBytes = 10,
                        IsFavorite = true,
                        PostFiles = [new PostFile { LibraryId = library.Id, RelativePath = "b/tagged.png" }],
                        PostTags =
                        [
                            new PostTag { TagId = smile.Id, Source = PostTagSource.Manual },
                            new PostTag { TagId = smile.Id, Source = PostTagSource.Ai },
                            new PostTag { TagId = artist.Id, Source = PostTagSource.Danbooru },
                            new PostTag { TagId = folder.Id, Source = PostTagSource.Folder },
                        ],
                        Sources =
                        [
                            new PostSource { Url = "https://second", Order = 1 },
                            new PostSource { Url = "https://first", Order = 0 },
                        ],
                    },
                    new Post
                    {
                        ContentHash = "folder-only",
                        SizeBytes = 20,
                        PostFiles = [new PostFile { LibraryId = library.Id, RelativePath = "a/folder-only.png" }],
                        PostTags = [new PostTag { TagId = folder.Id, Source = PostTagSource.Folder }],
                    });
                await db.SaveChangesAsync();
            }

            var job = new ExportLibraryMetadataJob(
                provider.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<ExportLibraryMetadataJob>.Instance);
            await job.ExecuteAsync(new JobContext { CancellationToken = CancellationToken.None });

            var lines = await File.ReadAllLinesAsync(Path.Combine(root, ExportLibraryMetadataJob.ExportFileName));
            var line = Assert.Single(lines);
            using var json = JsonDocument.Parse(line);
            var entry = json.RootElement;

            Assert.Equal("b/tagged.png", entry.GetProperty("path").GetString());
            Assert.Equal("tagged", entry.GetProperty("hash").GetString());
            Assert.True(entry.GetProperty("favorite").GetBoolean());
            Assert.Equal(["some_artist"], ReadStrings(entry.GetProperty("tags").GetProperty("artist")));
            Assert.Equal(["smile"], ReadStrings(entry.GetProperty("tags").GetProperty("general")));
            Assert.Equal(["https://first", "https://second"], ReadStrings(entry.GetProperty("sources")));
            Assert.Single(Directory.GetFiles(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string[] ReadStrings(JsonElement array)
        => array.EnumerateArray().Select(e => e.GetString()!).ToArray();
}
