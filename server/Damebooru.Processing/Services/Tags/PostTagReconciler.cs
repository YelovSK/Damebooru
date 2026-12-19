using Damebooru.Core.Entities;
using Damebooru.Data;

namespace Damebooru.Processing.Services;

internal sealed record PostTagReconciliationTarget(string Name, TagCategoryKind Category);

internal sealed record PostTagReconciliationResult(int AddedTags, int RemovedTags, int UpdatedTagCategories);

internal static class PostTagReconciler
{
    /// <summary>
    /// Makes the post's links from <paramref name="source"/> match the desired tags.
    /// The post must be tracked with its PostTags and their Tag loaded.
    /// </summary>
    public static async Task<PostTagReconciliationResult> ReconcileAsync(
        DamebooruDbContext db,
        Post post,
        PostTagSource source,
        IEnumerable<PostTagReconciliationTarget> desiredTags,
        CancellationToken cancellationToken)
    {
        var desired = desiredTags
            .Select(tag => tag with { Name = Tag.NormalizeName(tag.Name) })
            .Where(tag => tag.Name.Length > 0)
            .ToList();
        var tagsByName = await TagResolver.ResolveAsync(db, desired.Select(tag => (tag.Name, tag.Category)), cancellationToken);

        // Several names can resolve to one tag through aliases.
        var categoryByTag = desired
            .GroupBy(tag => tagsByName[tag.Name])
            .ToDictionary(group => group.Key, group => TagResolver.PreferredCategory(group.Select(tag => tag.Category)));

        var removed = 0;
        foreach (var link in post.PostTags.Where(link => link.Source == source && !categoryByTag.ContainsKey(link.Tag)).ToList())
        {
            db.PostTags.Remove(link);
            post.PostTags.Remove(link);
            removed++;
        }

        var added = 0;
        var updatedCategories = 0;
        foreach (var (tag, category) in categoryByTag)
        {
            if (tag.Category == TagCategoryKind.General && category != TagCategoryKind.General)
            {
                tag.Category = category;
                updatedCategories++;
            }

            if (post.PostTags.Any(link => link.Source == source && link.Tag == tag))
            {
                continue;
            }

            var link = new PostTag
            {
                PostId = post.Id,
                Tag = tag,
                Source = source
            };
            db.PostTags.Add(link);
            post.PostTags.Add(link);
            added++;
        }

        return new PostTagReconciliationResult(added, removed, updatedCategories);
    }
}
