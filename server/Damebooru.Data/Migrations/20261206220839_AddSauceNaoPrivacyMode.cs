using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSauceNaoPrivacyMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SauceNaoPrivacyMode",
                table: "PostAutoTagScans",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SauceNaoPrivacyMode",
                table: "AutoTagDiscoverySettings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.UpdateData(
                table: "AutoTagDiscoverySettings",
                keyColumn: "Id",
                keyValue: 1,
                column: "SauceNaoPrivacyMode",
                value: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SauceNaoPrivacyMode",
                table: "PostAutoTagScans");

            migrationBuilder.DropColumn(
                name: "SauceNaoPrivacyMode",
                table: "AutoTagDiscoverySettings");
        }
    }
}
