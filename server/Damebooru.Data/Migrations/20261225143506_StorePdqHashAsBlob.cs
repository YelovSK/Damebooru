using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261225143506_StorePdqHashAsBlob : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Raw SQL because EF changes a column's type by rebuilding the table, which drops the triggers on Posts.
        migrationBuilder.Sql(
            """
            ALTER TABLE Posts ADD COLUMN PdqHashBytes BLOB NULL;
            UPDATE Posts SET PdqHashBytes = unhex(PdqHash256) WHERE ContentType LIKE 'image/%' AND length(PdqHash256) = 64;
            ALTER TABLE Posts DROP COLUMN PdqHash256;
            ALTER TABLE Posts RENAME COLUMN PdqHashBytes TO PdqHash256;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_Posts_PdqHash256",
            table: "Posts",
            column: "PdqHash256");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Posts_PdqHash256",
            table: "Posts");

        migrationBuilder.Sql(
            """
            ALTER TABLE Posts ADD COLUMN PdqHashHex TEXT NULL;
            UPDATE Posts SET PdqHashHex = lower(hex(PdqHash256)) WHERE PdqHash256 IS NOT NULL;
            ALTER TABLE Posts DROP COLUMN PdqHash256;
            ALTER TABLE Posts RENAME COLUMN PdqHashHex TO PdqHash256;
            """);
    }
}
