using Damebooru.Core.Entities;
using Damebooru.Processing.Pipeline;

namespace Damebooru.Tests;

public class QueryParserTests
{
    [Fact]
    public void Parse_EmptyQuery_ReturnsDefaults()
    {
        var parsed = QueryParser.Parse("   ");

        Assert.Empty(parsed.IncludedTags);
        Assert.Empty(parsed.ExcludedTags);
        Assert.Equal(SearchSortField.FileModifiedDate, parsed.SortField);
        Assert.Equal(SearchSortDirection.Desc, parsed.SortDirection);
        Assert.Null(parsed.TagCount);
        Assert.Null(parsed.FavoriteFilter);
    }

    [Fact]
    public void Parse_TagsAndNegatedTags_MapsCorrectly()
    {
        var parsed = QueryParser.Parse("cat -dog artist\\:foo");

        Assert.Equal(["cat", "artist:foo"], parsed.IncludedTags);
        Assert.Equal(["dog"], parsed.ExcludedTags);
    }

    [Fact]
    public void Parse_RatingDirective_MapsRatingsAndUnrated()
    {
        var parsed = QueryParser.Parse("rating:g,none -rating:explicit");

        Assert.Equal([null, PostRating.General], parsed.IncludedRatings.Order());
        Assert.Equal([PostRating.Explicit], parsed.ExcludedRatings);
    }

    [Fact]
    public void Parse_TypeDirective_MapsIncludedAndExcludedMediaTypes()
    {
        var parsed = QueryParser.Parse("type:image,mp4 -type:gif");

        Assert.Contains(PostMediaType.Image, parsed.IncludedMediaTypes);
        Assert.Contains(PostMediaType.Video, parsed.IncludedMediaTypes);
        Assert.Contains(PostMediaType.Animation, parsed.ExcludedMediaTypes);
    }

    [Theory]
    [InlineData("12", 12, 13)]
    [InlineData("=12", 12, 13)]
    [InlineData(">12", 13, null)]
    [InlineData(">=12", 12, null)]
    [InlineData("<12", null, 12)]
    [InlineData("<=12", null, 13)]
    [InlineData("5..12", 5, 13)]
    [InlineData("5..", 5, null)]
    [InlineData("..12", null, 13)]
    public void Parse_TagCountDirective_ParsesOperatorsAndRanges(string value, int? from, int? before)
    {
        var parsed = QueryParser.Parse("tag-count:" + value);

        Assert.Equal(new SearchRange<int>(from, before), parsed.TagCount);
    }

    [Theory]
    [InlineData("tag-count:abc")]
    [InlineData("width:..")]
    [InlineData("date:2024-13")]
    [InlineData("-width:>100")]
    public void Parse_InvalidOrNegatedRange_IsIgnoredInsteadOfBecomingATag(string query)
    {
        var parsed = QueryParser.Parse(query);

        Assert.Null(parsed.TagCount);
        Assert.Null(parsed.Width);
        Assert.Null(parsed.FileModifiedDate);
        Assert.Empty(parsed.IncludedTags);
        Assert.Empty(parsed.ExcludedTags);
    }

    [Theory]
    [InlineData("2024", "2024-01-01", "2025-01-01")]
    [InlineData("2024-05", "2024-05-01", "2024-06-01")]
    [InlineData("2024-05-03", "2024-05-03", "2024-05-04")]
    [InlineData(">2024", "2025-01-01", null)]
    [InlineData("<=2024-05", null, "2024-06-01")]
    [InlineData("2023..2024", "2023-01-01", "2025-01-01")]
    public void Parse_DateDirective_CoversTheWholeTypedPeriod(string value, string? from, string? before)
    {
        var parsed = QueryParser.Parse("date:" + value);

        Assert.Equal(new SearchRange<DateTime>(ParseDate(from), ParseDate(before)), parsed.FileModifiedDate);
    }

    [Fact]
    public void Parse_Ages_CountBackwardsFromNow()
    {
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

        Assert.Equal(new SearchRange<DateTime>(now.AddDays(-7), null), QueryParser.Parse("imported:<7d", now).ImportDate);
        Assert.Equal(new SearchRange<DateTime>(now.AddDays(-7), null), QueryParser.Parse("imported:7d", now).ImportDate);
        Assert.Equal(new SearchRange<DateTime>(null, now.AddMonths(-1)), QueryParser.Parse("imported:>1mo", now).ImportDate);
        Assert.Equal(new SearchRange<DateTime>(now.AddDays(-14), now.AddDays(-7)), QueryParser.Parse("date:1w..2w", now).FileModifiedDate);
    }

    [Theory]
    [InlineData("500", 500L, 501L)]
    [InlineData("2kb", 2048L, 3072L)]
    [InlineData("1.5mb", 1572864L, 1677721L)]
    [InlineData(">1gb", 2147483648L, null)]
    public void Parse_SizeDirective_ReadsUnitsAndPrecision(string value, long? from, long? before)
    {
        var parsed = QueryParser.Parse("size:" + value);

        Assert.Equal(new SearchRange<long>(from, before), parsed.SizeBytes);
    }

    [Theory]
    [InlineData("ratio:16:9", 16.0 / 9 - 0.01, 16.0 / 9 + 0.01)]
    [InlineData("ratio:16/9", 16.0 / 9 - 0.01, 16.0 / 9 + 0.01)]
    [InlineData("ratio:>1", 1.01, null)]
    public void Parse_RatioDirective_AllowsATolerance(string query, double? from, double? before)
    {
        var range = QueryParser.Parse(query).Ratio!;

        Assert.Equal(from ?? double.NaN, range.From ?? double.NaN, 1e-9);
        Assert.Equal(before ?? double.NaN, range.Before ?? double.NaN, 1e-9);
    }

    [Theory]
    [InlineData("sort:random", 0)]
    [InlineData("sort:random:4821", 4821)]
    public void Parse_RandomSort_ReadsTheSeed(string query, int seed)
    {
        var parsed = QueryParser.Parse(query);

        Assert.Equal(SearchSortField.Random, parsed.SortField);
        Assert.Equal(seed, parsed.RandomSeed);
    }

    [Fact]
    public void Parse_TildeTags_FormOneAnyOfGroup()
    {
        var parsed = QueryParser.Parse("~rem ~ram cat -~dog");

        Assert.Equal(["rem", "ram"], parsed.AnyOfTags);
        Assert.Equal(["cat"], parsed.IncludedTags);
        Assert.Equal(["~dog"], parsed.ExcludedTags);
    }

    [Fact]
    public void Parse_SourceDirective_KeepsUrlsWithColons()
    {
        var parsed = QueryParser.Parse("source:none -source:https://pixiv.net,twitter");

        Assert.Equal(["none"], parsed.IncludedSources);
        Assert.Equal(["https://pixiv.net", "twitter"], parsed.ExcludedSources);
    }

    private static DateTime? ParseDate(string? value)
        => value == null ? null : DateTime.SpecifyKind(DateTime.Parse(value, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);

    [Fact]
    public void Parse_FavoriteDirective_HandlesNegation()
    {
        var parsed = QueryParser.Parse("-favorite:true");

        Assert.False(parsed.FavoriteFilter);
    }

    [Theory]
    [InlineData("better-copy:true", true)]
    [InlineData("bettercopy:no", false)]
    [InlineData("-better-copy:true", false)]
    public void Parse_BetterCopyDirective_HandlesNegation(string query, bool expected)
    {
        Assert.Equal(expected, QueryParser.Parse(query).BetterCopyFilter);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("inbox:true", true)]
    [InlineData("inbox:yes", true)]
    [InlineData("-inbox:true", false)]
    [InlineData("-inbox:false", true)]
    public void Parse_InboxDirective_DefaultsToSortedPosts(string query, bool expected)
    {
        var parsed = QueryParser.Parse(query);

        Assert.Equal(expected, parsed.InboxFilter);
        Assert.Empty(parsed.IncludedTags);
    }

    [Theory]
    [InlineData("sort:new", SearchSortField.FileModifiedDate, SearchSortDirection.Desc)]
    [InlineData("sort:old", SearchSortField.FileModifiedDate, SearchSortDirection.Asc)]
    [InlineData("sort:id:desc", SearchSortField.Id, SearchSortDirection.Desc)]
    [InlineData("sort:+id", SearchSortField.Id, SearchSortDirection.Asc)]
    [InlineData("sort:tag-count", SearchSortField.TagCount, SearchSortDirection.Asc)]
    [InlineData("sort:size_desc", SearchSortField.SizeBytes, SearchSortDirection.Desc)]
    public void Parse_SortDirective_ParsesSupportedSyntax(
        string query,
        SearchSortField expectedField,
        SearchSortDirection expectedDirection)
    {
        var parsed = QueryParser.Parse(query);

        Assert.Equal(expectedField, parsed.SortField);
        Assert.Equal(expectedDirection, parsed.SortDirection);
    }

    [Fact]
    public void Parse_FilenameDirective_SupportsMultipleValues()
    {
        var parsed = QueryParser.Parse("file:cat.png,dog.mp4 -filename:skip.webp");

        Assert.Equal(["cat.png", "dog.mp4"], parsed.IncludedFilenames);
        Assert.Equal(["skip.webp"], parsed.ExcludedFilenames);
    }
}
