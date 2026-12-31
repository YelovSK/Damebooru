using Damebooru.Core.Entities;

namespace Damebooru.Processing.Services.AutoTagging;

internal abstract record BooruTagStep
{
    public sealed record Fetch(PostBooruMatch Match) : BooruTagStep;

    public sealed record Search(AutoTagProvider Provider) : BooruTagStep;
}

/// <summary>
/// Works out what auto-tagging a post should do next from what already happened and the current settings.
/// The answer is never stored, so changing a setting can't invalidate anything.
/// </summary>
internal static class BooruTagPlan
{
    /// <summary>The boorus go first: they find exact files, and don't spend the limited reverse image searches.</summary>
    public static readonly AutoTagProvider[] SearchOrder =
    [
        AutoTagProvider.Danbooru,
        AutoTagProvider.Gelbooru,
        AutoTagProvider.SauceNao,
        AutoTagProvider.Iqdb,
    ];

    /// <param name="enabledProviders">In the order to ask them.</param>
    /// <param name="refreshSince">Set to redo everything last done before this time.</param>
    public static BooruTagStep? Next(
        string contentHash,
        IEnumerable<PostBooruSearch> searches,
        IEnumerable<PostBooruMatch> matches,
        IEnumerable<AutoTagProvider> enabledProviders,
        DateTime now,
        DateTime? refreshSince = null)
    {
        var activeMatches = matches.Where(match => match.Status != BooruMatchStatus.Rejected).ToList();
        if (activeMatches.Find(match => IsFetchDue(match, now, refreshSince)) is { } due)
        {
            return new BooruTagStep.Fetch(due);
        }

        if (activeMatches.Count > 0)
        {
            return null;
        }

        var searchesByProvider = searches
            .Where(search => IsCurrent(search, contentHash) && !(search.SearchedAtUtc < refreshSince))
            .ToDictionary(search => search.Provider);
        foreach (var provider in enabledProviders)
        {
            if (!searchesByProvider.TryGetValue(provider, out var search))
            {
                return new BooruTagStep.Search(provider);
            }

            // Wait for a failed provider rather than move on: the ones after it are less reliable or limited.
            if (search.Outcome == BooruSearchOutcome.Failed)
            {
                return IsRetryDue(search.RetryAtUtc, now) ? new BooruTagStep.Search(provider) : null;
            }
        }

        return null;
    }

    /// <summary>
    /// When the post was last refreshed: its matches fetched, or every enabled provider asked if there are none.
    /// <see cref="DateTime.MinValue"/> if part of that never happened.
    /// </summary>
    public static DateTime LastRefreshed(
        string contentHash,
        IEnumerable<PostBooruSearch> searches,
        IEnumerable<PostBooruMatch> matches,
        IEnumerable<AutoTagProvider> enabledProviders)
    {
        var activeMatches = matches.Where(match => match.Status != BooruMatchStatus.Rejected).ToList();
        return activeMatches.Count > 0
            ? activeMatches.Min(match => match.CheckedAtUtc ?? DateTime.MinValue)
            : enabledProviders.Min(provider => searches
                .FirstOrDefault(search => search.Provider == provider && IsCurrent(search, contentHash))?.SearchedAtUtc ?? DateTime.MinValue);
    }

    public static bool IsCurrent(PostBooruSearch search, string contentHash)
        => string.Equals(search.ContentHash, contentHash, StringComparison.OrdinalIgnoreCase);

    private static bool IsFetchDue(PostBooruMatch match, DateTime now, DateTime? refreshSince)
        => match.Status == BooruMatchStatus.Pending
            || (match.Status == BooruMatchStatus.Failed && IsRetryDue(match.RetryAtUtc, now))
            || (refreshSince != null && !(match.CheckedAtUtc >= refreshSince));

    private static bool IsRetryDue(DateTime? retryAt, DateTime now) => retryAt == null || retryAt <= now;
}
