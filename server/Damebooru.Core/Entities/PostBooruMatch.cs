namespace Damebooru.Core.Entities;

/// <summary>A booru post showing the same picture. A post has at most one per booru, besides rejected ones.</summary>
public class PostBooruMatch
{
    public int PostId { get; set; }
    public Post Post { get; set; } = null!;

    public AutoTagProvider Booru { get; set; }
    public long ExternalPostId { get; set; }

    public AutoTagProvider FoundBy { get; set; }
    public decimal? Similarity { get; set; }

    public BooruMatchStatus Status { get; set; }

    /// <summary>When the booru post was last requested, successfully or not.</summary>
    public DateTime? CheckedAtUtc { get; set; }

    /// <summary>When to request it again after a failure.</summary>
    public DateTime? RetryAtUtc { get; set; }
    public string? Error { get; set; }

    public PostRating? Rating { get; set; }

    // The booru's file. Gelbooru doesn't report file sizes.
    public int? FileWidth { get; set; }
    public int? FileHeight { get; set; }
    public long? FileSizeBytes { get; set; }
}
