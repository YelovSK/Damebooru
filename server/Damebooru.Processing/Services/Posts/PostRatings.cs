using Damebooru.Core.Entities;

namespace Damebooru.Processing.Services;

internal static class PostRatings
{
    /// <summary>
    /// Sets the rating unless a higher-priority source already set one. A missing rating only clears what the same source set,
    /// so a provider that has no answer doesn't wipe another source's rating.
    /// </summary>
    public static void Apply(Post post, PostRating? rating, PostRatingSource source)
    {
        if (rating == null)
        {
            if (post.RatingSource == source)
            {
                post.Rating = null;
                post.RatingSource = null;
            }

            return;
        }

        if (post.RatingSource > source)
        {
            return;
        }

        post.Rating = rating;
        post.RatingSource = source;
    }

    /// <summary>Reads Danbooru's letters and the words Gelbooru and the AI sidecar use.</summary>
    public static PostRating? Parse(string? value)
        => value?.Trim().ToLowerInvariant() switch
        {
            "g" or "general" or "safe" => PostRating.General,
            "s" or "sensitive" => PostRating.Sensitive,
            "q" or "questionable" => PostRating.Questionable,
            "e" or "explicit" => PostRating.Explicit,
            _ => null,
        };
}
