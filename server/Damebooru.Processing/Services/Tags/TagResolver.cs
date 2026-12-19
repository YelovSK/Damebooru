using Damebooru.Core.Entities;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services;

/// <summary>
/// The one place tag names become tags, so aliases apply to every source (manual, folder, AI, boorus).
/// </summary>
internal static class TagResolver
{
    public static Task<Dictionary<string, Tag>> ResolveAsync(
        DamebooruDbContext db,
        IEnumerable<string> names,
        CancellationToken cancellationToken = default)
        => ResolveAsync(db, names.Select(name => (name, TagCategoryKind.General)), cancellationToken);

    /// <summary>
    /// Maps each normalized name to its tag: the alias target, else the tag with that name, else a new tag
    /// (added to the context, not saved) with the given category.
    /// </summary>
    public static async Task<Dictionary<string, Tag>> ResolveAsync(
        DamebooruDbContext db,
        IEnumerable<(string Name, TagCategoryKind Category)> tags,
        CancellationToken cancellationToken = default)
    {
        var categoryByName = tags
            .Select(tag => (Name: Tag.NormalizeName(tag.Name), tag.Category))
            .Where(tag => tag.Name.Length > 0)
            .GroupBy(tag => tag.Name)
            .ToDictionary(group => group.Key, group => PreferredCategory(group.Select(tag => tag.Category)));
        if (categoryByName.Count == 0)
        {
            return [];
        }

        var canonicalByName = await CanonicalNamesAsync(db, categoryByName.Keys, cancellationToken);
        var canonicalNames = canonicalByName.Values.Distinct().ToList();

        // Tags added earlier in this unit of work aren't in the database yet.
        var tagsByName = db.Tags.Local
            .Where(tag => canonicalNames.Contains(tag.Name))
            .ToDictionary(tag => tag.Name);
        foreach (var tag in await db.Tags.Where(tag => canonicalNames.Contains(tag.Name)).ToListAsync(cancellationToken))
        {
            tagsByName[tag.Name] = tag;
        }

        var result = new Dictionary<string, Tag>();
        foreach (var (name, category) in categoryByName)
        {
            var canonicalName = canonicalByName[name];
            if (!tagsByName.TryGetValue(canonicalName, out var tag))
            {
                tag = new Tag { Name = canonicalName, Category = category };
                db.Tags.Add(tag);
                tagsByName[canonicalName] = tag;
            }

            result[name] = tag;
        }

        return result;
    }

    /// <summary>Maps each name to its alias target's name, or to itself when it isn't an alias.</summary>
    public static async Task<Dictionary<string, string>> CanonicalNamesAsync(
        DamebooruDbContext db,
        IEnumerable<string> names,
        CancellationToken cancellationToken = default)
    {
        var distinctNames = names.Distinct().ToList();
        var targets = await db.TagAliases
            .AsNoTracking()
            .Where(alias => distinctNames.Contains(alias.Name))
            .Select(alias => new { alias.Name, TargetName = alias.TargetTag.Name })
            .ToDictionaryAsync(alias => alias.Name, alias => alias.TargetName, cancellationToken);

        return distinctNames.ToDictionary(name => name, name => targets.GetValueOrDefault(name, name));
    }

    public static TagCategoryKind PreferredCategory(IEnumerable<TagCategoryKind> categories)
        => categories.FirstOrDefault(category => category != TagCategoryKind.General, TagCategoryKind.General);
}
