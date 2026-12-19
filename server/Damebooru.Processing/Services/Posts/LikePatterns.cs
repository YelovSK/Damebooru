namespace Damebooru.Processing.Services;

internal static class LikePatterns
{
    public const string EscapeCharacter = "\\";

    /// <summary>Turns <c>*</c> (and <c>?</c> when allowed) into LIKE wildcards; everything else matches literally.</summary>
    public static string FromWildcards(string text, bool questionMarkWildcard = false)
    {
        var pattern = new System.Text.StringBuilder(text.Length + 2);
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '*':
                    pattern.Append('%');
                    break;
                case '?' when questionMarkWildcard:
                    pattern.Append('_');
                    break;
                case '%' or '_' or '\\':
                    pattern.Append('\\').Append(ch);
                    break;
                default:
                    pattern.Append(ch);
                    break;
            }
        }

        return pattern.ToString();
    }

    /// <summary>Like <see cref="FromWildcards"/>, but text without wildcards matches anywhere.</summary>
    public static string Contains(string text, bool questionMarkWildcard = false)
    {
        var hasWildcard = text.Contains('*') || (questionMarkWildcard && text.Contains('?'));
        var pattern = FromWildcards(text, questionMarkWildcard);
        return hasWildcard ? pattern : $"%{pattern}%";
    }
}
