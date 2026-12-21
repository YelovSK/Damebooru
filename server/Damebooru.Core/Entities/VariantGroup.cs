namespace Damebooru.Core.Entities;

/// <summary>Posts the user confirmed to be versions of the same picture. A post is in at most one group.</summary>
public class VariantGroup
{
    public int Id { get; set; }

    public ICollection<Post> Posts { get; set; } = new List<Post>();
}
