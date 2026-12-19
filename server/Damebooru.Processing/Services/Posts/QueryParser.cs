using System.Globalization;
using System.Text.RegularExpressions;
using Damebooru.Core.Entities;
using Damebooru.Processing.Services;

namespace Damebooru.Processing.Pipeline;

public enum PostMediaType
{
    Image,
    Animation,
    Video
}

public enum SearchSortField
{
    FileModifiedDate,
    ImportDate,
    TagCount,
    Width,
    Height,
    SizeBytes,
    Id,
    Random
}

public enum SearchSortDirection
{
    Asc,
    Desc
}

/// <summary>Values from <see cref="From"/> (inclusive) up to <see cref="Before"/> (exclusive); a null bound is open.</summary>
public sealed record SearchRange<T>(T? From, T? Before) where T : struct, IComparable<T>
{
    public static readonly SearchRange<T> All = new(null, null);

    public SearchRange<T> Intersect(SearchRange<T> other) => new(
        From is { } a && other.From is { } b ? (a.CompareTo(b) >= 0 ? a : b) : From ?? other.From,
        Before is { } c && other.Before is { } d ? (c.CompareTo(d) <= 0 ? c : d) : Before ?? other.Before);
}

public class SearchQuery
{
    public List<string> IncludedTags { get; set; } = new();
    public List<string> ExcludedTags { get; set; } = new();
    // Tags prefixed with ~: a post needs at least one of them.
    public List<string> AnyOfTags { get; set; } = new();
    public List<string> IncludedFilenames { get; set; } = new();
    public List<string> ExcludedFilenames { get; set; } = new();
    // "none" stands for posts without sources.
    public List<string> IncludedSources { get; set; } = new();
    public List<string> ExcludedSources { get; set; } = new();
    public HashSet<PostMediaType> IncludedMediaTypes { get; set; } = [];
    public HashSet<PostMediaType> ExcludedMediaTypes { get; set; } = [];
    // null stands for unrated posts.
    public HashSet<PostRating?> IncludedRatings { get; set; } = [];
    public HashSet<PostRating?> ExcludedRatings { get; set; } = [];
    public SearchRange<int>? TagCount { get; set; }
    public SearchRange<int>? Width { get; set; }
    public SearchRange<int>? Height { get; set; }
    public SearchRange<double>? Ratio { get; set; }
    public SearchRange<long>? SizeBytes { get; set; }
    public SearchRange<DateTime>? FileModifiedDate { get; set; }
    public SearchRange<DateTime>? ImportDate { get; set; }
    public bool? FavoriteFilter { get; set; }
    // Posts where a booru has the same picture with more pixels.
    public bool? BetterCopyFilter { get; set; }
    // Selects posts with a file waiting in an inbox, instead of posts in the library. A library post with an inbox copy is both.
    public bool InboxFilter { get; set; }
    public SearchSortField SortField { get; set; } = SearchSortField.FileModifiedDate;
    public SearchSortDirection SortDirection { get; set; } = SearchSortDirection.Desc;
    public int RandomSeed { get; set; }
}

public static class QueryParser
{
    private const double RatioTolerance = 0.01;

    public static SearchQuery Parse(string query, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        var result = new SearchQuery();
        if (string.IsNullOrWhiteSpace(query)) return result;

        var parts = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            var isNegated = part.StartsWith('-');
            var token = isNegated ? part[1..] : part;
            if (string.IsNullOrWhiteSpace(token))
            {
                continue;
            }

            if (TryParseDirective(result, token, isNegated, now))
            {
                continue;
            }

            if (!isNegated && token.Length > 1 && token[0] == '~')
            {
                result.AnyOfTags.Add(UnescapeToken(token[1..]));
                continue;
            }

            var unescapedToken = UnescapeToken(token);
            if (isNegated)
            {
                result.ExcludedTags.Add(unescapedToken);
            }
            else
            {
                result.IncludedTags.Add(unescapedToken);
            }
        }

        return result;
    }

    private static bool TryParseDirective(SearchQuery result, string token, bool isNegated, DateTime now)
    {
        var separatorIndex = IndexOfUnescapedColon(token);
        if (separatorIndex <= 0 || separatorIndex == token.Length - 1)
        {
            return false;
        }

        var key = UnescapeToken(token[..separatorIndex]).Trim().ToLowerInvariant();
        var value = UnescapeToken(token[(separatorIndex + 1)..]).Trim();
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (key is "type")
        {
            var parsedAny = false;
            foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!TryParseMediaType(raw, out var mediaType))
                {
                    continue;
                }

                parsedAny = true;
                if (isNegated)
                {
                    result.ExcludedMediaTypes.Add(mediaType);
                }
                else
                {
                    result.IncludedMediaTypes.Add(mediaType);
                }
            }

            return parsedAny;
        }

        if (key is "rating")
        {
            var parsedAny = false;
            foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                PostRating? rating;
                if (raw.Equals("none", StringComparison.OrdinalIgnoreCase) || raw.Equals("unrated", StringComparison.OrdinalIgnoreCase))
                {
                    rating = null;
                }
                else if (PostRatings.Parse(raw) is { } parsed)
                {
                    rating = parsed;
                }
                else
                {
                    continue;
                }

                parsedAny = true;
                (isNegated ? result.ExcludedRatings : result.IncludedRatings).Add(rating);
            }

            return parsedAny;
        }

        // Negated ranges are ignored rather than turned into tags; a range with both bounds says the same more clearly.
        switch (key)
        {
            case "tag-count" or "tagcount":
                SetRange<int>(value, isNegated, TryParseInteger, range => result.TagCount = range);
                return true;
            case "width":
                SetRange<int>(value, isNegated, TryParseInteger, range => result.Width = range);
                return true;
            case "height":
                SetRange<int>(value, isNegated, TryParseInteger, range => result.Height = range);
                return true;
            case "ratio" or "aspect":
                SetRange<double>(value, isNegated, TryParseRatio, range => result.Ratio = range);
                return true;
            case "size" or "filesize":
                SetRange<long>(value, isNegated, TryParseSize, range => result.SizeBytes = range);
                return true;
            case "date":
                SetRange<DateTime>(value, isNegated, (string text, out ValueSpan<DateTime> span) => TryParseDate(text, now, out span), range => result.FileModifiedDate = range);
                return true;
            case "imported" or "import-date":
                SetRange<DateTime>(value, isNegated, (string text, out ValueSpan<DateTime> span) => TryParseDate(text, now, out span), range => result.ImportDate = range);
                return true;
        }

        if (key is "favorite" or "fav")
        {
            if (!TryParseBoolean(value, out var favoriteValue))
            {
                return true;
            }

            result.FavoriteFilter = isNegated ? !favoriteValue : favoriteValue;
            return true;
        }

        if (key is "better-copy" or "bettercopy")
        {
            if (TryParseBoolean(value, out var betterCopyValue))
            {
                result.BetterCopyFilter = isNegated ? !betterCopyValue : betterCopyValue;
            }

            return true;
        }

        if (key is "inbox")
        {
            if (TryParseBoolean(value, out var inboxValue))
            {
                result.InboxFilter = isNegated ? !inboxValue : inboxValue;
            }

            return true;
        }

        if (key is "sort" or "order")
        {
            if (TryParseRandomSort(value, out var seed))
            {
                result.SortField = SearchSortField.Random;
                result.SortDirection = SearchSortDirection.Asc;
                result.RandomSeed = seed;
            }
            else if (TryParseSort(value, out var sortField, out var sortDirection))
            {
                result.SortField = sortField;
                result.SortDirection = sortDirection;
            }

            return true;
        }

        if (key is "filename" or "file")
        {
            var parsedAny = false;
            foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                parsedAny = true;
                if (isNegated)
                {
                    result.ExcludedFilenames.Add(raw);
                }
                else
                {
                    result.IncludedFilenames.Add(raw);
                }
            }

            return parsedAny;
        }

        if (key is "source")
        {
            foreach (var raw in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                (isNegated ? result.ExcludedSources : result.IncludedSources).Add(raw);
            }

            return true;
        }

        return false;
    }

    private static bool TryParseBoolean(string value, out bool result)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "1":
            case "true":
            case "yes":
            case "on":
                result = true;
                return true;
            case "0":
            case "false":
            case "no":
            case "off":
                result = false;
                return true;
            default:
                result = false;
                return false;
        }
    }

    private static bool TryParseMediaType(string value, out PostMediaType mediaType)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "image":
            case "img":
                mediaType = PostMediaType.Image;
                return true;
            case "gif":
            case "animation":
            case "animated":
                mediaType = PostMediaType.Animation;
                return true;
            case "video":
            case "mp4":
            case "webm":
                mediaType = PostMediaType.Video;
                return true;
            default:
                mediaType = default;
                return false;
        }
    }

    private static bool TryParseSort(string value, out SearchSortField field, out SearchSortDirection direction)
    {
        var normalized = value.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized))
        {
            field = default;
            direction = default;
            return false;
        }

        var explicitDirection = (SearchSortDirection?)null;

        // Preferred syntax: sort:<field>[:asc|desc]
        var fieldToken = normalized;
        var separatorIndex = normalized.IndexOf(':');
        if (separatorIndex >= 0)
        {
            fieldToken = normalized[..separatorIndex].Trim();
            var directionToken = normalized[(separatorIndex + 1)..].Trim();
            if (string.IsNullOrEmpty(fieldToken) || string.IsNullOrEmpty(directionToken) || directionToken.Contains(':'))
            {
                field = default;
                direction = default;
                return false;
            }

            if (!TryParseSortDirection(directionToken, out var parsedDirection))
            {
                field = default;
                direction = default;
                return false;
            }

            explicitDirection = parsedDirection;
        }
        else
        {
            // Backward compatibility: sort:+id / sort:-id / sort:id_asc / sort:id_desc
            if (fieldToken.StartsWith('+'))
            {
                explicitDirection = SearchSortDirection.Asc;
                fieldToken = fieldToken[1..];
            }
            else if (fieldToken.StartsWith('-'))
            {
                explicitDirection = SearchSortDirection.Desc;
                fieldToken = fieldToken[1..];
            }

            if (fieldToken.EndsWith("_asc", StringComparison.Ordinal))
            {
                explicitDirection ??= SearchSortDirection.Asc;
                fieldToken = fieldToken[..^4];
            }
            else if (fieldToken.EndsWith("_desc", StringComparison.Ordinal))
            {
                explicitDirection ??= SearchSortDirection.Desc;
                fieldToken = fieldToken[..^5];
            }
        }

        switch (fieldToken)
        {
            case "new":
            case "newest":
                field = SearchSortField.FileModifiedDate;
                direction = explicitDirection ?? SearchSortDirection.Desc;
                return true;
            case "old":
            case "oldest":
                field = SearchSortField.FileModifiedDate;
                direction = explicitDirection ?? SearchSortDirection.Asc;
                return true;
            case "date":
            case "modified-date":
            case "file-date":
            case "file-modified-date":
                field = SearchSortField.FileModifiedDate;
                direction = explicitDirection ?? SearchSortDirection.Asc;
                return true;
            case "import-date":
            case "imported-date":
                field = SearchSortField.ImportDate;
                direction = explicitDirection ?? SearchSortDirection.Asc;
                return true;
            case "tag-count":
            case "tagcount":
            case "tags":
                field = SearchSortField.TagCount;
                direction = explicitDirection ?? SearchSortDirection.Asc;
                return true;
            case "id":
                field = SearchSortField.Id;
                direction = explicitDirection ?? SearchSortDirection.Asc;
                return true;
            case "width":
                field = SearchSortField.Width;
                direction = explicitDirection ?? SearchSortDirection.Asc;
                return true;
            case "height":
                field = SearchSortField.Height;
                direction = explicitDirection ?? SearchSortDirection.Asc;
                return true;
            case "size":
            case "size-bytes":
            case "filesize":
                field = SearchSortField.SizeBytes;
                direction = explicitDirection ?? SearchSortDirection.Asc;
                return true;
            default:
                field = default;
                direction = default;
                return false;
        }
    }

    private static bool TryParseSortDirection(string value, out SearchSortDirection direction)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "asc":
                direction = SearchSortDirection.Asc;
                return true;
            case "desc":
                direction = SearchSortDirection.Desc;
                return true;
            default:
                direction = default;
                return false;
        }
    }

    private static bool TryParseRandomSort(string value, out int seed)
    {
        seed = 0;
        var parts = value.Trim().ToLowerInvariant().Split(':');
        return parts[0] == "random"
            && (parts.Length == 1 || (parts.Length == 2 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out seed)));
    }

    // A typed value covers a span: 5 is [5, 6), 2024-05 the whole month, 1.5mb up to 1.6mb. Operators compare
    // against the span, so >2024 starts in 2025 and <=2024 includes all of it. Ages (7d) are points in time
    // counted backwards, so their operators flip: <7d is newer than seven days ago.
    private readonly record struct ValueSpan<T>(T Low, T High, bool IsAge = false);

    private delegate bool SpanParser<T>(string text, out ValueSpan<T> span);

    private static void SetRange<T>(string value, bool isNegated, SpanParser<T> parse, Action<SearchRange<T>> set)
        where T : struct, IComparable<T>
    {
        if (!isNegated && TryParseRange(value, parse, out var range))
        {
            set(range);
        }
    }

    private static bool TryParseRange<T>(string text, SpanParser<T> parse, out SearchRange<T> range)
        where T : struct, IComparable<T>
    {
        range = SearchRange<T>.All;
        var dots = text.IndexOf("..", StringComparison.Ordinal);
        if (dots < 0)
        {
            return TryParseComparison(text, parse, out range);
        }

        var low = text[..dots].Trim();
        var high = text[(dots + 2)..].Trim();
        if (low.Length == 0 && high.Length == 0)
        {
            return false;
        }

        if (low.Length > 0)
        {
            if (!TryParseComparison(">=" + low, parse, out var from))
            {
                return false;
            }

            range = range.Intersect(from);
        }

        if (high.Length > 0)
        {
            if (!TryParseComparison("<=" + high, parse, out var to))
            {
                return false;
            }

            range = range.Intersect(to);
        }

        return true;
    }

    private static bool TryParseComparison<T>(string text, SpanParser<T> parse, out SearchRange<T> range)
        where T : struct, IComparable<T>
    {
        range = SearchRange<T>.All;
        var operatorLength = text.StartsWith(">=") || text.StartsWith("<=") ? 2 : text.Length > 0 && text[0] is '>' or '<' or '=' ? 1 : 0;
        var @operator = text[..operatorLength];
        if (!parse(text[operatorLength..].Trim().ToLowerInvariant(), out var span))
        {
            return false;
        }

        if (span.IsAge)
        {
            @operator = @operator switch
            {
                ">" => "<",
                ">=" => "<=",
                "<=" => ">=",
                _ => ">",
            };
        }

        range = @operator switch
        {
            ">" => new SearchRange<T>(span.High, null),
            ">=" => new SearchRange<T>(span.Low, null),
            "<" => new SearchRange<T>(null, span.Low),
            "<=" => new SearchRange<T>(null, span.High),
            _ => new SearchRange<T>(span.Low, span.High),
        };
        return true;
    }

    private static bool TryParseInteger(string text, out ValueSpan<int> span)
    {
        var parsed = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value < int.MaxValue;
        span = new ValueSpan<int>(value, value + 1);
        return parsed;
    }

    private static bool TryParseRatio(string text, out ValueSpan<double> span)
    {
        span = default;
        var parts = text.Split(':', '/');
        if (parts.Length > 2
            || !double.TryParse(parts[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var ratio))
        {
            return false;
        }

        if (parts.Length == 2)
        {
            if (!double.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var divisor) || divisor <= 0)
            {
                return false;
            }

            ratio /= divisor;
        }

        span = new ValueSpan<double>(ratio - RatioTolerance, ratio + RatioTolerance);
        return true;
    }

    private static readonly Regex SizePattern = new(@"^(\d+)(?:\.(\d+))?(b|kb|mb|gb)?$", RegexOptions.Compiled);

    private static bool TryParseSize(string text, out ValueSpan<long> span)
    {
        span = default;
        var match = SizePattern.Match(text);
        if (!match.Success)
        {
            return false;
        }

        var unit = match.Groups[3].Value switch
        {
            "kb" => 1024L,
            "mb" => 1024L * 1024,
            "gb" => 1024L * 1024 * 1024,
            _ => 1L,
        };
        var fraction = match.Groups[2].Value;
        var value = decimal.Parse($"{match.Groups[1].Value}.{(fraction.Length > 0 ? fraction : "0")}", CultureInfo.InvariantCulture);
        if (value * unit >= long.MaxValue / 2)
        {
            return false;
        }

        // The precision typed sets the span's width: 1.5mb covers up to 1.6mb.
        var step = Math.Max(1L, (long)(unit / (decimal)Math.Pow(10, fraction.Length)));
        var low = (long)(value * unit);
        span = new ValueSpan<long>(low, low + step);
        return true;
    }

    private static readonly Regex DatePattern = new(@"^(\d{4})(?:-(\d{1,2})(?:-(\d{1,2}))?)?$", RegexOptions.Compiled);
    private static readonly Regex AgePattern = new(@"^(\d{1,5})(d|w|mo|y)$", RegexOptions.Compiled);

    private static bool TryParseDate(string text, DateTime now, out ValueSpan<DateTime> span)
    {
        span = default;
        var age = AgePattern.Match(text);
        if (age.Success)
        {
            var amount = int.Parse(age.Groups[1].Value, CultureInfo.InvariantCulture);
            var point = age.Groups[2].Value switch
            {
                "d" => now.AddDays(-amount),
                "w" => now.AddDays(-7 * amount),
                "mo" => now.AddMonths(-amount),
                _ => now.AddYears(-Math.Min(amount, now.Year - 1)),
            };
            span = new ValueSpan<DateTime>(point, point, IsAge: true);
            return true;
        }

        var date = DatePattern.Match(text);
        if (!date.Success)
        {
            return false;
        }

        var year = int.Parse(date.Groups[1].Value, CultureInfo.InvariantCulture);
        var month = date.Groups[2].Success ? int.Parse(date.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
        var day = date.Groups[3].Success ? int.Parse(date.Groups[3].Value, CultureInfo.InvariantCulture) : 1;
        if (year is < 1 or > 9998 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        var start = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc);
        var end = date.Groups[3].Success ? start.AddDays(1) : date.Groups[2].Success ? start.AddMonths(1) : start.AddYears(1);
        span = new ValueSpan<DateTime>(start, end);
        return true;
    }

    private static int IndexOfUnescapedColon(string value)
    {
        var escaped = false;
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (ch == '\\')
            {
                escaped = true;
                continue;
            }

            if (ch == ':')
            {
                return i;
            }
        }

        return -1;
    }

    private static string UnescapeToken(string token)
    {
        if (string.IsNullOrEmpty(token) || token.IndexOf('\\') < 0)
        {
            return token;
        }

        Span<char> buffer = token.Length <= 256 ? stackalloc char[token.Length] : new char[token.Length];
        var writeIndex = 0;
        var escaped = false;

        for (var i = 0; i < token.Length; i++)
        {
            var ch = token[i];
            if (escaped)
            {
                buffer[writeIndex++] = ch;
                escaped = false;
                continue;
            }

            if (ch == '\\')
            {
                escaped = true;
                continue;
            }

            buffer[writeIndex++] = ch;
        }

        if (escaped)
        {
            buffer[writeIndex++] = '\\';
        }

        return new string(buffer[..writeIndex]);
    }
}
