namespace Damebooru.Core.Entities;

/// <summary>Danbooru's content ratings, which both boorus and the AI taggers use.</summary>
public enum PostRating
{
    General = 0,
    Sensitive = 1,
    Questionable = 2,
    Explicit = 3
}

/// <summary>Where a post's rating came from, in ascending priority: a source never overwrites a higher one.</summary>
public enum PostRatingSource
{
    Ai = 0,
    Gelbooru = 1,
    Danbooru = 2,
    Manual = 3
}
