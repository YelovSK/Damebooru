using Damebooru.Core.Entities;
using Damebooru.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Damebooru.Tests;

/// <summary>
/// The triggers are raw SQL that EF doesn't know about, and SQLite rebuilds a table to alter a column, so a later
/// migration can silently drop or break them. These run the real migrations and check the triggers survived.
/// </summary>
public sealed class MigrationSchemaTests : IAsyncLifetime
{
    private static readonly string[] ExpectedTriggers =
    [
        "trg_postfiles_ad_post_file_modified_date",
        "trg_postfiles_ai_post_file_modified_date",
        "trg_postfiles_au_post_file_modified_date",
        "trg_posttags_ad_update_tag_postcount",
        "trg_posttags_ai_update_tag_postcount",
        "trg_posttags_au_update_tag_postcount",
    ];

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private DamebooruDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new DamebooruDbContext(new DbContextOptionsBuilder<DamebooruDbContext>().UseSqlite(_connection).Options);
        await _db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Migrations_CreateEveryTrigger()
    {
        var triggers = await _db.Database
            .SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type = 'trigger' ORDER BY name")
            .ToListAsync();

        Assert.Equal(ExpectedTriggers.Order(StringComparer.Ordinal), triggers.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task PostFileTriggers_KeepPostFileModifiedDateAtEarliestFile()
    {
        var later = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc);
        var earlier = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        var post = await AddPostAsync(later);

        var earlierFile = new PostFile { PostId = post.Id, LibraryId = post.PostFiles.First().LibraryId, RelativePath = "copy.png", FileModifiedDate = earlier };
        _db.PostFiles.Add(earlierFile);
        await _db.SaveChangesAsync();
        Assert.Equal(earlier, await GetFileModifiedDateAsync(post.Id));

        _db.PostFiles.Remove(earlierFile);
        await _db.SaveChangesAsync();
        Assert.Equal(later, await GetFileModifiedDateAsync(post.Id));
    }

    [Fact]
    public async Task StorePdqHashAsBlob_KeepsHashesBothWays()
    {
        var hash = Enumerable.Range(0, 32).Select(i => (byte)(i * 8)).ToArray();
        var post = await AddPostAsync(DateTime.UtcNow);
        post.PdqHash256 = hash;
        await _db.SaveChangesAsync();
        var migrator = _db.GetService<IMigrator>();

        await migrator.MigrateAsync("20261221200313_ReplaceDuplicateGroupsWithRelations");
        var hex = await _db.Database.SqlQueryRaw<string>("SELECT PdqHash256 AS Value FROM Posts").SingleAsync();
        await migrator.MigrateAsync();

        Assert.Equal(Convert.ToHexStringLower(hash), hex);
        Assert.Equal(hash, await _db.Posts.AsNoTracking().Select(p => p.PdqHash256).SingleAsync());
    }

    [Fact]
    public async Task SimplifyJobExecutionResult_KeepsSummariesAndErrors()
    {
        var migrator = _db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261225152325_DropPostTagPostIdSourceIndex");
        await _db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO JobExecutions (JobKey, JobName, Status, StartTime, FinalText, ErrorMessage, ActivityText) VALUES
                ('done', 'Done', 2, '2026-05-01', 'Summary.', NULL, NULL),
                ('interrupted', 'Interrupted', 4, '2026-05-02', NULL, 'Restarted.', 'Working...');
            """);

        await migrator.MigrateAsync();

        Assert.Equal(["Summary.", "Restarted."], await _db.JobExecutions.OrderBy(e => e.Id).Select(e => e.Result).ToListAsync());
    }

    private async Task<Post> AddPostAsync(DateTime fileModifiedDate)
    {
        var library = new Library { Name = "Library", Path = "/library" };
        _db.Libraries.Add(library);
        await _db.SaveChangesAsync();

        var post = new Post
        {
            ImportDate = DateTime.UtcNow,
            ContentHash = Guid.NewGuid().ToString("N"),
            ContentType = "image/png",
            PostFiles = [new PostFile { LibraryId = library.Id, RelativePath = "a.png", FileModifiedDate = fileModifiedDate }],
        };
        _db.Posts.Add(post);
        await _db.SaveChangesAsync();
        return post;
    }

    private Task<DateTime> GetFileModifiedDateAsync(int postId)
        => _db.Posts.AsNoTracking().Where(p => p.Id == postId).Select(p => p.FileModifiedDate).SingleAsync();
}
