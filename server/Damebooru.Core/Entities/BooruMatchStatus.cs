namespace Damebooru.Core.Entities;

public enum BooruMatchStatus
{
    /// <summary>The booru post's tags were never fetched.</summary>
    Pending = 0,
    Fetched = 1,

    /// <summary>The booru no longer has the post.</summary>
    Gone = 2,
    Failed = 3,

    /// <summary>The user said it's the wrong picture. Kept so that searches don't bring it back.</summary>
    Rejected = 4,
}
