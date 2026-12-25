using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261225151516_RemovePostAuditEntries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // EF doesn't know these triggers; left behind, they would fail every write to the tables they watch.
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS trg_posts_au_audit_is_favorite;
            DROP TRIGGER IF EXISTS trg_posts_au_audit_rating;
            DROP TRIGGER IF EXISTS trg_postsources_ad_audit;
            DROP TRIGGER IF EXISTS trg_postsources_ai_audit;
            DROP TRIGGER IF EXISTS trg_postsources_au_audit_url;
            DROP TRIGGER IF EXISTS trg_posttags_ad_audit;
            DROP TRIGGER IF EXISTS trg_posttags_ai_audit;
            """);

        migrationBuilder.DropTable(
            name: "PostAuditEntries");
    }

    /// <summary>Restores the empty table only; without its triggers nothing writes to it.</summary>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PostAuditEntries",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                PostId = table.Column<int>(type: "INTEGER", nullable: false),
                Entity = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Field = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                NewValue = table.Column<string>(type: "TEXT", nullable: true),
                OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                OldValue = table.Column<string>(type: "TEXT", nullable: true),
                Operation = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostAuditEntries", x => x.Id);
                table.ForeignKey(
                    name: "FK_PostAuditEntries_Posts_PostId",
                    column: x => x.PostId,
                    principalTable: "Posts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PostAuditEntries_OccurredAtUtc",
            table: "PostAuditEntries",
            column: "OccurredAtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_PostAuditEntries_PostId_Id",
            table: "PostAuditEntries",
            columns: new[] { "PostId", "Id" });
    }
}
