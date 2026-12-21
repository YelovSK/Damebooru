namespace Damebooru.Core.Entities;

public enum PostPairStatus
{
    /// <summary>Found by the duplicate scan and not reviewed yet. Replaced on every scan.</summary>
    Suggested = 0,

    /// <summary>The user decided the posts have nothing to do with each other, so the scan skips them.</summary>
    NotRelated = 1
}

/// <summary>Two posts that look alike, stored once with the lower post id first.</summary>
public class PostPair
{
    public int PostAId { get; set; }
    public Post PostA { get; set; } = null!;

    public int PostBId { get; set; }
    public Post PostB { get; set; } = null!;

    public PostPairStatus Status { get; set; }

    /// <summary>Set only for suggestions.</summary>
    public int? SimilarityPercent { get; set; }
}
