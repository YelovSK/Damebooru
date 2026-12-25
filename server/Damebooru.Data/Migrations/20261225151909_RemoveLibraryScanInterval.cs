using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261225151909_RemoveLibraryScanInterval : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Raw SQL because EF drops a column by rebuilding the table, which most other tables reference.
        migrationBuilder.Sql("ALTER TABLE Libraries DROP COLUMN ScanInterval;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<TimeSpan>(
            name: "ScanInterval",
            table: "Libraries",
            type: "TEXT",
            nullable: false,
            defaultValue: new TimeSpan(1, 0, 0));
    }
}
