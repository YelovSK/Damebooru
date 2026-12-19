namespace Damebooru.Core.Entities;

/// <summary>A suggested implication the user turned down, so it isn't suggested again.</summary>
public class TagImplicationDismissal
{
    public int TagId { get; set; }
    public Tag Tag { get; set; } = null!;

    public int ImpliedTagId { get; set; }
    public Tag ImpliedTag { get; set; } = null!;
}
