using Damebooru.Core.Entities;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace Damebooru.Processing.Services;

public class FolderTaggingService
{
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    public async Task SyncPostFolderTagsAsync(
        DamebooruDbContext dbContext,
        IReadOnlyCollection<int> postIds,
        CancellationToken cancellationToken = default)
    {
        if (postIds.Count == 0)
        {
            return;
        }

        var normalizedPostIds = postIds
            .Where(id => id > 0)
            .Distinct()
            .ToList();
        if (normalizedPostIds.Count == 0)
        {
            return;
        }

        var postFiles = await dbContext.PostFiles
            .AsNoTracking()
            .Where(pf => normalizedPostIds.Contains(pf.PostId) && pf.Library.Kind != LibraryKind.Inbox)
            .Select(pf => new { pf.PostId, pf.RelativePath })
            .ToListAsync(cancellationToken);
        var existingTagIdsByPost = (await dbContext.PostTags
                .AsNoTracking()
                .Where(pt => normalizedPostIds.Contains(pt.PostId) && pt.Source == PostTagSource.Folder)
                .Select(pt => new { pt.PostId, pt.TagId })
                .ToListAsync(cancellationToken))
            .GroupBy(link => link.PostId)
            .ToDictionary(group => group.Key, group => group.Select(link => link.TagId).ToHashSet());
        var folderNamesByPost = postFiles
            .GroupBy(pf => pf.PostId)
            .ToDictionary(group => group.Key, group => group.SelectMany(pf => GetFolderTags(pf.RelativePath)).ToHashSet());
        var tagsByName = await TagResolver.ResolveAsync(
            dbContext,
            folderNamesByPost.Values.SelectMany(names => names).Distinct(),
            cancellationToken);

        foreach (var postId in normalizedPostIds)
        {
            // New tags have no id yet, so they never match an existing link.
            var desiredTags = folderNamesByPost.TryGetValue(postId, out var names)
                ? names.Select(name => tagsByName[name]).Distinct().ToList()
                : [];
            var desiredTagIds = desiredTags.Select(tag => tag.Id).ToHashSet();
            var existingTagIds = existingTagIdsByPost.GetValueOrDefault(postId) ?? [];

            foreach (var tagId in existingTagIds.Where(tagId => !desiredTagIds.Contains(tagId)))
            {
                dbContext.PostTags.Remove(new PostTag
                {
                    PostId = postId,
                    TagId = tagId,
                    Source = PostTagSource.Folder,
                });
            }

            foreach (var tag in desiredTags.Where(tag => !existingTagIds.Contains(tag.Id)))
            {
                dbContext.PostTags.Add(new PostTag
                {
                    PostId = postId,
                    Tag = tag,
                    Source = PostTagSource.Folder,
                });
            }
        }
    }

    internal static List<string> GetFolderTags(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return [];
        }

        var normalizedPath = relativePath.Trim().Replace('\\', '/');
        var lastSeparator = normalizedPath.LastIndexOf('/');
        if (lastSeparator <= 0)
        {
            return [];
        }

        var directoryPart = normalizedPath[..lastSeparator];
        var segments = directoryPart
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var result = new List<string>(segments.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var segment in segments)
        {
            var normalizedTag = NormalizeSegment(segment);
            if (string.IsNullOrEmpty(normalizedTag))
            {
                continue;
            }

            if (normalizedTag.Length > 100)
            {
                normalizedTag = Tag.NormalizeName(normalizedTag[..100]);
            }

            if (seen.Add(normalizedTag))
            {
                result.Add(normalizedTag);
            }
        }

        return result;
    }

    private static string NormalizeSegment(string segment)
    {
        if (string.IsNullOrWhiteSpace(segment))
        {
            return string.Empty;
        }

        var collapsedWhitespace = WhitespaceRegex.Replace(segment.Trim(), "_");
        return Tag.NormalizeName(collapsedWhitespace);
    }
}
