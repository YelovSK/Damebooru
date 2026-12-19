using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261219134126_AddPostRatings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Rating",
            table: "Posts",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "RatingSource",
            table: "Posts",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "Rating",
            table: "PostAutoTagScanSteps",
            type: "INTEGER",
            nullable: true);

        // The AI taggers' rating predictions used to be applied as general tags (Camie's "rating_general",
        // PixAI's "rating:g"). Turn them into AI ratings, keeping the most severe one, and drop the tags.
        const string ratingTagNames = "'rating_general', 'rating_g', 'rating_sensitive', 'rating_s', 'rating_questionable', 'rating_q', 'rating_explicit', 'rating_e'";
        migrationBuilder.Sql(
            $"""
            UPDATE Posts
            SET Rating = (
                    SELECT MAX(CASE t.Name
                        WHEN 'rating_general' THEN 0 WHEN 'rating_g' THEN 0
                        WHEN 'rating_sensitive' THEN 1 WHEN 'rating_s' THEN 1
                        WHEN 'rating_questionable' THEN 2 WHEN 'rating_q' THEN 2
                        WHEN 'rating_explicit' THEN 3 WHEN 'rating_e' THEN 3
                    END)
                    FROM PostTags pt JOIN Tags t ON t.Id = pt.TagId
                    WHERE pt.PostId = Posts.Id AND pt.Source = 2 AND t.Name IN ({ratingTagNames})),
                RatingSource = 0
            WHERE EXISTS (
                SELECT 1 FROM PostTags pt JOIN Tags t ON t.Id = pt.TagId
                WHERE pt.PostId = Posts.Id AND pt.Source = 2 AND t.Name IN ({ratingTagNames}));
            """);
        migrationBuilder.Sql(
            $"""
            DELETE FROM PostTags
            WHERE Source = 2 AND TagId IN (SELECT Id FROM Tags WHERE Name IN ({ratingTagNames}));
            """);
        migrationBuilder.Sql(
            $"""
            DELETE FROM Tags
            WHERE Name IN ({ratingTagNames}) AND NOT EXISTS (SELECT 1 FROM PostTags WHERE TagId = Tags.Id);
            """);

        migrationBuilder.Sql(
            """
            CREATE TRIGGER trg_posts_au_audit_rating
            AFTER UPDATE OF Rating ON Posts
            WHEN OLD.Rating IS NOT NEW.Rating
            BEGIN
                INSERT INTO PostAuditEntries (PostId, OccurredAtUtc, Entity, Operation, Field, OldValue, NewValue)
                VALUES (
                    NEW.Id,
                    CURRENT_TIMESTAMP,
                    'Post',
                    'Update',
                    'Rating',
                    CASE OLD.Rating WHEN 0 THEN 'general' WHEN 1 THEN 'sensitive' WHEN 2 THEN 'questionable' WHEN 3 THEN 'explicit' END,
                    CASE NEW.Rating WHEN 0 THEN 'general' WHEN 1 THEN 'sensitive' WHEN 2 THEN 'questionable' WHEN 3 THEN 'explicit' END);
            END;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_posts_au_audit_rating;");

        migrationBuilder.DropColumn(
            name: "Rating",
            table: "Posts");

        migrationBuilder.DropColumn(
            name: "RatingSource",
            table: "Posts");

        migrationBuilder.DropColumn(
            name: "Rating",
            table: "PostAutoTagScanSteps");
    }
}
