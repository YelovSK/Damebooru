namespace Damebooru.Core.Entities;

/// <summary>
/// Posts with <see cref="Tag"/> also get <see cref="ImpliedTag"/>, stored as links with
/// <see cref="PostTagSource.Implication"/> that the context keeps in sync on every save.
/// Chains apply transitively.
/// </summary>
public class TagImplication
{
    public int TagId { get; set; }
    public Tag Tag { get; set; } = null!;

    public int ImpliedTagId { get; set; }
    public Tag ImpliedTag { get; set; } = null!;
}
