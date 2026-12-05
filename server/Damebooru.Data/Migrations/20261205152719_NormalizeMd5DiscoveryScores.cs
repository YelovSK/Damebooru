using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeMd5DiscoveryScores : Migration
    {
        // Danbooru (1) and Gelbooru (2) md5 matches were scored 1 while every other match is a 0-100 percentage.
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE PostAutoTagScanCandidates
                SET Similarity = '100.0'
                WHERE DiscoveryProvider IN (1, 2) AND CAST(Similarity AS REAL) = 1;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE PostAutoTagScanCandidates
                SET Similarity = '1.0'
                WHERE DiscoveryProvider IN (1, 2) AND CAST(Similarity AS REAL) = 100;
                """);
        }
    }
}
