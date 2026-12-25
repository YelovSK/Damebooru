using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261225152325_DropPostTagPostIdSourceIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_PostTags_PostId_Source",
            table: "PostTags");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_PostTags_PostId_Source",
            table: "PostTags",
            columns: new[] { "PostId", "Source" });
    }
}
