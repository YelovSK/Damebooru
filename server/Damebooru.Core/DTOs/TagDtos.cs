using System.ComponentModel.DataAnnotations;
using Damebooru.Core.Entities;

namespace Damebooru.Core.DTOs;

public class TagDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public TagCategoryKind Category { get; set; }
    public int Usages { get; set; }
    public List<PostTagSource> Sources { get; set; } = [];

    /// <summary>The alias a tag search matched when the tag's own name didn't.</summary>
    public string? MatchedAlias { get; set; }

    public static List<TagDto> FromLinks(IEnumerable<PostTagLink> links)
        => links
            .GroupBy(link => new { link.TagId, link.Name, link.Category, link.PostCount })
            .OrderBy(group => GetCategoryDisplayOrder(group.Key.Category))
            .ThenBy(group => group.Key.Name)
            .Select(group => new TagDto
            {
                Id = group.Key.TagId,
                Name = group.Key.Name,
                Category = group.Key.Category,
                Usages = group.Key.PostCount,
                Sources = group.Select(link => link.Source).Distinct().OrderBy(source => source).ToList(),
            })
            .ToList();

    private static int GetCategoryDisplayOrder(TagCategoryKind category)
        => category switch
        {
            TagCategoryKind.Artist => 0,
            TagCategoryKind.Character => 1,
            TagCategoryKind.Copyright => 2,
            TagCategoryKind.Meta => 3,
            _ => 4,
        };
}

/// <summary>One source's link between a post and a tag; a tag has one per source.</summary>
public sealed record PostTagLink(int TagId, string Name, TagCategoryKind Category, int PostCount, PostTagSource Source);

public class CreateTagDto
{
    [Required]
    [MinLength(1)]
    public string Name { get; set; } = string.Empty;
    public TagCategoryKind Category { get; set; } = TagCategoryKind.General;
}

public class UpdateTagDto
{
    [Required]
    [MinLength(1)]
    public string Name { get; set; } = string.Empty;
    public TagCategoryKind Category { get; set; } = TagCategoryKind.General;
}

public class MergeTagDto
{
    [Required]
    [Range(1, int.MaxValue)]
    public int TargetTagId { get; set; }
}

public class AddTagAliasDto
{
    [Required]
    [MinLength(1)]
    public string Name { get; set; } = string.Empty;
}

public class TagImplicationsDto
{
    public List<TagDto> Implies { get; set; } = [];
    public List<TagDto> ImpliedBy { get; set; } = [];
}

public class AddTagImplicationDto
{
    [Required]
    [Range(1, int.MaxValue)]
    public int ImpliedTagId { get; set; }
}

public class TagImplicationSuggestionDto
{
    public TagDto Tag { get; set; } = null!;
    public TagDto ImpliedTag { get; set; } = null!;
    public int PostCount { get; set; }
    public int SharedPostCount { get; set; }
}

public class TagImplicationDto
{
    public TagDto Tag { get; set; } = null!;
    public TagDto ImpliedTag { get; set; } = null!;
}

public class TagImplicationListDto
{
    public List<TagImplicationDto> Items { get; set; } = [];
    public int TotalCount { get; set; }
}

public class TagImplicationSuggestionListDto
{
    public List<TagImplicationSuggestionDto> Items { get; set; } = [];
    public int TotalCount { get; set; }
}

/// <summary>Empty or null category lists allow every category.</summary>
public sealed record TagImplicationSuggestionFilter(
    int MinSharePercent,
    int MinPosts,
    IReadOnlyCollection<TagCategoryKind>? TagCategories,
    IReadOnlyCollection<TagCategoryKind>? ImpliedCategories);

public class TagImplicationPairDto
{
    [Range(1, int.MaxValue)]
    public int TagId { get; set; }

    [Range(1, int.MaxValue)]
    public int ImpliedTagId { get; set; }
}

public class TagImplicationPairsDto
{
    [Required]
    public List<TagImplicationPairDto> Pairs { get; set; } = [];
}

public class TagImplicationBulkResultDto
{
    public int Added { get; set; }
    public int Skipped { get; set; }
}

public class TagListDto
{
    public List<TagDto> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}
