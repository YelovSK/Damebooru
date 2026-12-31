using System.ComponentModel.DataAnnotations;

namespace Damebooru.Core.Entities;

/// <summary>What a provider last answered when asked where a post's image is on the boorus. No row means it was never asked.</summary>
public class PostBooruSearch
{
    public int PostId { get; set; }
    public Post Post { get; set; } = null!;

    public AutoTagProvider Provider { get; set; }

    /// <summary>The content that was searched for. The answer says nothing about the post once its content differs.</summary>
    [MaxLength(64)]
    public string ContentHash { get; set; } = string.Empty;

    public BooruSearchOutcome Outcome { get; set; }
    public DateTime SearchedAtUtc { get; set; }

    /// <summary>When to ask again after a failure.</summary>
    public DateTime? RetryAtUtc { get; set; }
    public string? Error { get; set; }
}
