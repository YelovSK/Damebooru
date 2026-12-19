using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261219200606_AddBooruFileInfo : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "FileHeight",
            table: "PostAutoTagScanSteps",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "FileSizeBytes",
            table: "PostAutoTagScanSteps",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "FileWidth",
            table: "PostAutoTagScanSteps",
            type: "INTEGER",
            nullable: true);

        // Booru metadata fetched before this has no file info. Queue those metadata steps again so the next
        // auto-tag run fills it in, without repeating discovery.
        migrationBuilder.Sql(
            """
            UPDATE PostAutoTagScans SET Status = 2
            WHERE Status = 3 AND EXISTS (
                SELECT 1 FROM PostAutoTagScanSteps s WHERE s.ScanId = PostAutoTagScans.Id AND s.Kind = 1 AND s.Status = 2);
            """);
        migrationBuilder.Sql("UPDATE PostAutoTagScanSteps SET Status = 0 WHERE Kind = 1 AND Status = 2;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "FileHeight",
            table: "PostAutoTagScanSteps");

        migrationBuilder.DropColumn(
            name: "FileSizeBytes",
            table: "PostAutoTagScanSteps");

        migrationBuilder.DropColumn(
            name: "FileWidth",
            table: "PostAutoTagScanSteps");
    }
}
