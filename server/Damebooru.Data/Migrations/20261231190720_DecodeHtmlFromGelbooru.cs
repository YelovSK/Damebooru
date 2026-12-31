using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Damebooru.Data.Migrations;

/// <inheritdoc />
public partial class _20261231190720_DecodeHtmlFromGelbooru : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TEMP TABLE EncodedTags AS
            SELECT Id, Name
            FROM (SELECT Id, Name AS EncodedName, replace(replace(replace(replace(replace(Name, '&#039;', ''''), '&quot;', '"'), '&lt;', '<'), '&gt;', '>'), '&amp;', '&') AS Name FROM Tags)
            WHERE Name <> EncodedName;

            INSERT OR IGNORE INTO PostTags (PostId, TagId, Source)
            SELECT link.PostId, tag.Id, link.Source
            FROM EncodedTags encoded
            JOIN Tags tag ON tag.Name = encoded.Name
            JOIN PostTags link ON link.TagId = encoded.Id;

            DELETE FROM Tags WHERE Id IN (SELECT encoded.Id FROM EncodedTags encoded JOIN Tags tag ON tag.Name = encoded.Name);

            UPDATE Tags SET Name = encoded.Name FROM EncodedTags encoded WHERE encoded.Id = Tags.Id;

            DROP TABLE EncodedTags;
            """);

        migrationBuilder.Sql("""
            DELETE FROM PostSources
            WHERE Url LIKE '%&amp;%'
                AND EXISTS (SELECT 1 FROM PostSources other WHERE other.PostId = PostSources.PostId AND other.Url = replace(PostSources.Url, '&amp;', '&'));

            UPDATE PostSources SET Url = replace(Url, '&amp;', '&') WHERE Url LIKE '%&amp;%';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
