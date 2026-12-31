using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261231185103_ReplaceAutoTagScansWithBooruMatches : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Md5Hash",
            table: "Posts",
            type: "TEXT",
            maxLength: 32,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "PostBooruMatches",
            columns: table => new
            {
                PostId = table.Column<int>(type: "INTEGER", nullable: false),
                Booru = table.Column<int>(type: "INTEGER", nullable: false),
                ExternalPostId = table.Column<long>(type: "INTEGER", nullable: false),
                FoundBy = table.Column<int>(type: "INTEGER", nullable: false),
                Similarity = table.Column<decimal>(type: "TEXT", nullable: true),
                Status = table.Column<int>(type: "INTEGER", nullable: false),
                CheckedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                RetryAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                Error = table.Column<string>(type: "TEXT", nullable: true),
                Rating = table.Column<int>(type: "INTEGER", nullable: true),
                FileWidth = table.Column<int>(type: "INTEGER", nullable: true),
                FileHeight = table.Column<int>(type: "INTEGER", nullable: true),
                FileSizeBytes = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostBooruMatches", x => new { x.PostId, x.Booru, x.ExternalPostId });
                table.ForeignKey(
                    name: "FK_PostBooruMatches_Posts_PostId",
                    column: x => x.PostId,
                    principalTable: "Posts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PostBooruSearches",
            columns: table => new
            {
                PostId = table.Column<int>(type: "INTEGER", nullable: false),
                Provider = table.Column<int>(type: "INTEGER", nullable: false),
                ContentHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Outcome = table.Column<int>(type: "INTEGER", nullable: false),
                SearchedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                RetryAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                Error = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostBooruSearches", x => new { x.PostId, x.Provider });
                table.ForeignKey(
                    name: "FK_PostBooruSearches_Posts_PostId",
                    column: x => x.PostId,
                    principalTable: "Posts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PostBooruMatches_PostId_Booru",
            table: "PostBooruMatches",
            columns: new[] { "PostId", "Booru" },
            unique: true,
            filter: "\"Status\" <> 4");

        migrationBuilder.Sql("""
            UPDATE Posts SET Md5Hash = (
                SELECT scan.Md5Hash FROM PostAutoTagScans scan
                WHERE scan.PostId = Posts.Id AND scan.ContentHash = Posts.ContentHash);
            """);

        // Scans could keep several candidates per booru. The one its tags came from wins, then the most similar.
        // Candidates without a finished metadata step become pending, and a skipped step means the booru post was gone.
        migrationBuilder.Sql("""
            INSERT INTO PostBooruMatches (PostId, Booru, ExternalPostId, FoundBy, Similarity, Status, CheckedAtUtc, RetryAtUtc, Error, Rating, FileWidth, FileHeight, FileSizeBytes)
            SELECT PostId, Provider, ExternalPostId, DiscoveryProvider, Similarity,
                CASE StepStatus WHEN 2 THEN 1 WHEN 5 THEN 2 WHEN 3 THEN 3 WHEN 4 THEN 3 ELSE 0 END,
                LastAttemptAtUtc, NextRetryAtUtc, LastError, Rating, FileWidth, FileHeight, FileSizeBytes
            FROM (
                SELECT scan.PostId, candidate.Provider, candidate.ExternalPostId, candidate.DiscoveryProvider, candidate.Similarity,
                    step.Status AS StepStatus, step.LastAttemptAtUtc, step.NextRetryAtUtc, step.LastError,
                    step.Rating, step.FileWidth, step.FileHeight, step.FileSizeBytes,
                    ROW_NUMBER() OVER (
                        PARTITION BY candidate.ScanId, candidate.Provider
                        ORDER BY step.Id IS NOT NULL DESC, CAST(candidate.Similarity AS REAL) DESC, candidate.Id) AS Rank
                FROM PostAutoTagScanCandidates candidate
                JOIN PostAutoTagScans scan ON scan.Id = candidate.ScanId
                LEFT JOIN PostAutoTagScanSteps step ON step.ScanId = candidate.ScanId AND step.Kind = 1
                    AND step.Provider = candidate.Provider AND step.ExternalPostId = candidate.ExternalPostId)
            WHERE Rank = 1;
            """);

        // Disabling a provider used to delete its candidates and the tags they brought, but the URLs it found were kept, best first.
        migrationBuilder.Sql("""
            INSERT INTO PostBooruMatches (PostId, Booru, ExternalPostId, FoundBy, Status)
            SELECT PostId, Booru, ExternalPostId, FoundBy, 0
            FROM (
                SELECT PostId, Booru, ExternalPostId, FoundBy,
                    ROW_NUMBER() OVER (PARTITION BY PostId, Booru ORDER BY SourceId) AS Rank
                FROM (
                    SELECT scan.PostId, source.Id AS SourceId, source.Provider AS FoundBy,
                        CASE WHEN source.Url LIKE 'https://danbooru.donmai.us/posts/%' THEN 1 ELSE 2 END AS Booru,
                        CASE WHEN source.Url LIKE 'https://danbooru.donmai.us/posts/%'
                            THEN CAST(substr(source.Url, length('https://danbooru.donmai.us/posts/') + 1) AS INTEGER)
                            ELSE CAST(substr(source.Url, length('https://gelbooru.com/index.php?page=post&s=view&id=') + 1) AS INTEGER)
                        END AS ExternalPostId
                    FROM PostAutoTagScanSources source
                    JOIN PostAutoTagScans scan ON scan.Id = source.ScanId
                    WHERE source.Provider IN (0, 3)
                        AND (source.Url LIKE 'https://danbooru.donmai.us/posts/%' OR source.Url LIKE 'https://gelbooru.com/index.php?page=post&s=view&id=%')
                        AND NOT EXISTS (SELECT 1 FROM PostAutoTagScanCandidates candidate WHERE candidate.ScanId = scan.Id))
                WHERE ExternalPostId > 0)
            WHERE Rank = 1;
            """);

        // Skipped steps are left out: they could mean anything from disabled to not needed, so those providers count as never asked.
        migrationBuilder.Sql("""
            INSERT INTO PostBooruSearches (PostId, Provider, ContentHash, Outcome, SearchedAtUtc, RetryAtUtc, Error)
            SELECT scan.PostId, step.Provider, scan.ContentHash,
                CASE
                    WHEN step.Status = 4 THEN 2
                    WHEN step.Status = 3 THEN 3
                    WHEN EXISTS (SELECT 1 FROM PostAutoTagScanCandidates candidate WHERE candidate.ScanId = scan.Id AND candidate.DiscoveryProvider = step.Provider) THEN 1
                    ELSE 0
                END,
                COALESCE(step.LastAttemptAtUtc, scan.LastCompletedAtUtc, scan.LastStartedAtUtc, CURRENT_TIMESTAMP),
                step.NextRetryAtUtc, step.LastError
            FROM PostAutoTagScanSteps step
            JOIN PostAutoTagScans scan ON scan.Id = step.ScanId
            WHERE step.Kind = 0 AND step.Status IN (2, 3, 4);
            """);

        migrationBuilder.DropTable(
            name: "PostAutoTagScanCandidates");

        migrationBuilder.DropTable(
            name: "PostAutoTagScanSources");

        migrationBuilder.DropTable(
            name: "PostAutoTagScanSteps");

        migrationBuilder.DropTable(
            name: "PostAutoTagScanTags");

        migrationBuilder.DropTable(
            name: "PostAutoTagScans");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PostBooruMatches");

        migrationBuilder.DropTable(
            name: "PostBooruSearches");

        // DropColumn would rebuild the table, which the triggers on it don't survive.
        migrationBuilder.Sql("ALTER TABLE Posts DROP COLUMN Md5Hash;");

        migrationBuilder.CreateTable(
            name: "PostAutoTagScans",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                PostId = table.Column<int>(type: "INTEGER", nullable: false),
                ContentHash = table.Column<string>(type: "TEXT", nullable: false),
                LastCompletedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                LastError = table.Column<string>(type: "TEXT", nullable: true),
                LastStartedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                Md5Hash = table.Column<string>(type: "TEXT", nullable: true),
                SauceNaoMinimumSimilarity = table.Column<decimal>(type: "TEXT", nullable: false),
                SauceNaoPrivacyMode = table.Column<bool>(type: "INTEGER", nullable: false),
                Status = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostAutoTagScans", x => x.Id);
                table.ForeignKey(
                    name: "FK_PostAutoTagScans_Posts_PostId",
                    column: x => x.PostId,
                    principalTable: "Posts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PostAutoTagScanCandidates",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                ScanId = table.Column<int>(type: "INTEGER", nullable: false),
                CanonicalUrl = table.Column<string>(type: "TEXT", nullable: false),
                DiscoveryProvider = table.Column<int>(type: "INTEGER", nullable: false),
                ExternalPostId = table.Column<long>(type: "INTEGER", nullable: false),
                Provider = table.Column<int>(type: "INTEGER", nullable: false),
                Similarity = table.Column<decimal>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostAutoTagScanCandidates", x => x.Id);
                table.ForeignKey(
                    name: "FK_PostAutoTagScanCandidates_PostAutoTagScans_ScanId",
                    column: x => x.ScanId,
                    principalTable: "PostAutoTagScans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PostAutoTagScanSources",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                ScanId = table.Column<int>(type: "INTEGER", nullable: false),
                Provider = table.Column<int>(type: "INTEGER", nullable: false),
                Url = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostAutoTagScanSources", x => x.Id);
                table.ForeignKey(
                    name: "FK_PostAutoTagScanSources_PostAutoTagScans_ScanId",
                    column: x => x.ScanId,
                    principalTable: "PostAutoTagScans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PostAutoTagScanSteps",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                ScanId = table.Column<int>(type: "INTEGER", nullable: false),
                AttemptCount = table.Column<int>(type: "INTEGER", nullable: false),
                ExternalPostId = table.Column<long>(type: "INTEGER", nullable: true),
                FileHeight = table.Column<int>(type: "INTEGER", nullable: true),
                FileSizeBytes = table.Column<long>(type: "INTEGER", nullable: true),
                FileWidth = table.Column<int>(type: "INTEGER", nullable: true),
                Kind = table.Column<int>(type: "INTEGER", nullable: false),
                LastAttemptAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                LastError = table.Column<string>(type: "TEXT", nullable: true),
                NextRetryAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                Provider = table.Column<int>(type: "INTEGER", nullable: false),
                Rating = table.Column<int>(type: "INTEGER", nullable: true),
                Status = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostAutoTagScanSteps", x => x.Id);
                table.ForeignKey(
                    name: "FK_PostAutoTagScanSteps_PostAutoTagScans_ScanId",
                    column: x => x.ScanId,
                    principalTable: "PostAutoTagScans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PostAutoTagScanTags",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                ScanId = table.Column<int>(type: "INTEGER", nullable: false),
                Category = table.Column<int>(type: "INTEGER", nullable: false),
                ExternalPostId = table.Column<long>(type: "INTEGER", nullable: true),
                Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Provider = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostAutoTagScanTags", x => x.Id);
                table.ForeignKey(
                    name: "FK_PostAutoTagScanTags_PostAutoTagScans_ScanId",
                    column: x => x.ScanId,
                    principalTable: "PostAutoTagScans",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PostAutoTagScanCandidates_ScanId_DiscoveryProvider_Provider_ExternalPostId",
            table: "PostAutoTagScanCandidates",
            columns: new[] { "ScanId", "DiscoveryProvider", "Provider", "ExternalPostId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PostAutoTagScans_PostId",
            table: "PostAutoTagScans",
            column: "PostId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PostAutoTagScans_Status_LastCompletedAtUtc",
            table: "PostAutoTagScans",
            columns: new[] { "Status", "LastCompletedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_PostAutoTagScanSources_ScanId_Provider_Url",
            table: "PostAutoTagScanSources",
            columns: new[] { "ScanId", "Provider", "Url" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PostAutoTagScanSteps_Provider_Status_NextRetryAtUtc",
            table: "PostAutoTagScanSteps",
            columns: new[] { "Provider", "Status", "NextRetryAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_PostAutoTagScanSteps_ScanId_Provider_Kind",
            table: "PostAutoTagScanSteps",
            columns: new[] { "ScanId", "Provider", "Kind" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PostAutoTagScanTags_ScanId_Provider_ExternalPostId_Name",
            table: "PostAutoTagScanTags",
            columns: new[] { "ScanId", "Provider", "ExternalPostId", "Name" },
            unique: true);
    }
}
