using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261219161305_AddTagImplications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TagImplicationDismissals",
            columns: table => new
            {
                TagId = table.Column<int>(type: "INTEGER", nullable: false),
                ImpliedTagId = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TagImplicationDismissals", x => new { x.TagId, x.ImpliedTagId });
                table.ForeignKey(
                    name: "FK_TagImplicationDismissals_Tags_ImpliedTagId",
                    column: x => x.ImpliedTagId,
                    principalTable: "Tags",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_TagImplicationDismissals_Tags_TagId",
                    column: x => x.TagId,
                    principalTable: "Tags",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "TagImplications",
            columns: table => new
            {
                TagId = table.Column<int>(type: "INTEGER", nullable: false),
                ImpliedTagId = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TagImplications", x => new { x.TagId, x.ImpliedTagId });
                table.ForeignKey(
                    name: "FK_TagImplications_Tags_ImpliedTagId",
                    column: x => x.ImpliedTagId,
                    principalTable: "Tags",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_TagImplications_Tags_TagId",
                    column: x => x.TagId,
                    principalTable: "Tags",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_TagImplicationDismissals_ImpliedTagId",
            table: "TagImplicationDismissals",
            column: "ImpliedTagId");

        migrationBuilder.CreateIndex(
            name: "IX_TagImplications_ImpliedTagId",
            table: "TagImplications",
            column: "ImpliedTagId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "TagImplicationDismissals");

        migrationBuilder.DropTable(
            name: "TagImplications");
    }
}
