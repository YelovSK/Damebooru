using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261221200313_ReplaceDuplicateGroupsWithRelations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "VariantGroups",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VariantGroups", x => x.Id);
            });

        // Raw SQL because EF adds foreign keys by rebuilding the table, which drops the triggers on Posts.
        migrationBuilder.Sql(
            """
            ALTER TABLE Posts ADD COLUMN VariantGroupId INTEGER NULL
                CONSTRAINT FK_Posts_VariantGroups_VariantGroupId REFERENCES VariantGroups (Id) ON DELETE SET NULL;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_Posts_VariantGroupId",
            table: "Posts",
            column: "VariantGroupId");

        migrationBuilder.CreateTable(
            name: "PostPairs",
            columns: table => new
            {
                PostAId = table.Column<int>(type: "INTEGER", nullable: false),
                PostBId = table.Column<int>(type: "INTEGER", nullable: false),
                Status = table.Column<int>(type: "INTEGER", nullable: false),
                SimilarityPercent = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PostPairs", x => new { x.PostAId, x.PostBId });
                table.ForeignKey(
                    name: "FK_PostPairs_Posts_PostAId",
                    column: x => x.PostAId,
                    principalTable: "Posts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_PostPairs_Posts_PostBId",
                    column: x => x.PostBId,
                    principalTable: "Posts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PostPairs_PostBId",
            table: "PostPairs",
            column: "PostBId");

        // Groups resolved with "keep all" become variants. Loosely similar ones are more likely false matches, so they are
        // left for the next scan, as are unresolved groups. Resolved groups can share posts, and those are merged into one.
        migrationBuilder.Sql(
            """
            CREATE TABLE VariantBackfill AS
            WITH RECURSIVE
            members AS (
                SELECT e.DuplicateGroupId AS GroupId, e.PostId
                FROM DuplicateGroupEntries e
                JOIN DuplicateGroups g ON g.Id = e.DuplicateGroupId
                WHERE g.IsResolved = 1 AND g.SimilarityPercent >= 50
            ),
            connected (RootId, GroupId) AS (
                SELECT GroupId, GroupId FROM members
                UNION
                SELECT c.RootId, other.GroupId
                FROM connected c
                JOIN members m ON m.GroupId = c.GroupId
                JOIN members other ON other.PostId = m.PostId
            )
            SELECT m.PostId, MIN(c.RootId) AS VariantGroupId
            FROM members m
            JOIN connected c ON c.GroupId = m.GroupId
            GROUP BY m.PostId;

            INSERT INTO VariantGroups (Id)
            SELECT VariantGroupId FROM VariantBackfill GROUP BY VariantGroupId HAVING COUNT(*) >= 2;

            UPDATE Posts SET VariantGroupId = b.VariantGroupId
            FROM VariantBackfill b
            WHERE b.PostId = Posts.Id AND b.VariantGroupId IN (SELECT Id FROM VariantGroups);

            DROP TABLE VariantBackfill;
            """);

        migrationBuilder.DropTable(
            name: "DuplicateGroupEntries");

        migrationBuilder.DropTable(
            name: "DuplicateGroups");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
        => throw new NotSupportedException("The replaced duplicate groups can't be restored. Use the backup made before the migration.");
}
