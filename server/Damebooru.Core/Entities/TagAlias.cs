using System.ComponentModel.DataAnnotations;

namespace Damebooru.Core.Entities;

/// <summary>
/// Another name for a tag: writing or searching this name means the target tag.
/// An alias name is never also a tag name, which keeps aliases from chaining.
/// </summary>
public class TagAlias
{
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    public int TargetTagId { get; set; }
    public Tag TargetTag { get; set; } = null!;
}
