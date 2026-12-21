using Damebooru.Core.Entities;
using Damebooru.Core.Paths;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services.Duplicates;

public class DuplicateWriteService(
    DamebooruDbContext context,
    FolderTaggingService folderTaggingService,
    PostRelationService postRelationService)
{
    /// <summary>
    /// Resolves copies of the same picture: the kept post takes over the others' favorite, rating, tags, sources and variants,
    /// and the others are removed.
    /// </summary>
    public async Task<Result> MergeDuplicatesAsync(
        int keepPostId,
        IReadOnlyCollection<int> removePostIds,
        bool deleteFiles,
        CancellationToken cancellationToken = default)
    {
        var removeIds = removePostIds.Distinct().ToList();
        if (removeIds.Count == 0 || removeIds.Contains(keepPostId))
        {
            return Error.InvalidInput("Select the post to keep and at least one other post to remove.");
        }

        var posts = await context.Posts
            .Where(p => p.Id == keepPostId || removeIds.Contains(p.Id))
            .Include(p => p.PostFiles)
                .ThenInclude(pf => pf.Library)
            .Include(p => p.PostTags)
            .Include(p => p.Sources)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        if (posts.Count != removeIds.Count + 1)
        {
            return Error.NotFound("Post not found.");
        }

        if (posts.Where(p => p.VariantGroupId != null).GroupBy(p => p.VariantGroupId).Any(group => group.Count() > 1))
        {
            return Error.InvalidInput("Some of these posts are marked as variants of each other.");
        }

        var keptPost = posts.Single(p => p.Id == keepPostId);
        var removedPosts = posts.Where(p => p.Id != keepPostId).ToList();

        // Saved before any file is deleted, so a failed deletion can't lose metadata.
        MergeMetadata(keptPost, removedPosts);
        await context.SaveChangesAsync(CancellationToken.None);

        return await RemovePostsAsync(removedPosts, deleteFiles, keepPostId);
    }

    public async Task<Result> RemoveDuplicateAsync(int postId, bool deleteFiles, CancellationToken cancellationToken = default)
    {
        var post = await context.Posts
            .Include(p => p.PostFiles)
                .ThenInclude(pf => pf.Library)
            .FirstOrDefaultAsync(p => p.Id == postId, cancellationToken);

        return post == null
            ? Error.NotFound("Post not found.")
            : await RemovePostsAsync([post], deleteFiles);
    }

    public async Task<Result> ExcludeExactDuplicateFileAsync(int postFileId, CancellationToken cancellationToken = default)
    {
        var postFile = await context.PostFiles
            .Include(pf => pf.Library)
            .Include(pf => pf.Post)
                .ThenInclude(p => p.PostFiles)
            .FirstOrDefaultAsync(pf => pf.Id == postFileId, cancellationToken);

        if (postFile == null)
        {
            return Error.NotFound("Duplicate file not found.");
        }

        if (postFile.Post.PostFiles.Count <= 1)
        {
            return Error.InvalidInput("Cannot exclude the last remaining file on a post.");
        }

        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken.None);

        var alreadyExcluded = await context.ExcludedFiles.AnyAsync(
            e => e.LibraryId == postFile.LibraryId && e.RelativePath == postFile.RelativePath,
            cancellationToken);

        if (!alreadyExcluded)
        {
            context.ExcludedFiles.Add(new ExcludedFile
            {
                LibraryId = postFile.LibraryId,
                RelativePath = postFile.RelativePath,
                ContentHash = postFile.Post.ContentHash,
                ExcludedDate = DateTime.UtcNow,
                Reason = "duplicate_resolution"
            });
        }

        var affectedPostId = postFile.PostId;
        context.PostFiles.Remove(postFile);
        await context.SaveChangesAsync(CancellationToken.None);
        await folderTaggingService.SyncPostFolderTagsAsync(context, [affectedPostId], CancellationToken.None);
        await context.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);

        return new Ok();
    }

    public async Task<Result> DeleteExactDuplicateFileAsync(int postFileId, CancellationToken cancellationToken = default)
    {
        var postFile = await context.PostFiles
            .Include(pf => pf.Library)
            .Include(pf => pf.Post)
                .ThenInclude(p => p.PostFiles)
            .FirstOrDefaultAsync(pf => pf.Id == postFileId, cancellationToken);

        if (postFile == null)
        {
            return Error.NotFound("Duplicate file not found.");
        }

        if (!SafeSubpathResolver.TryResolve(postFile.Library.Path, postFile.RelativePath, out var fullPath))
        {
            return Error.InvalidInput("Invalid file path.");
        }

        try
        {
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Error.Conflict($"Failed to delete file from disk: {ex.Message}");
        }

        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken.None);
        var affectedPostId = postFile.PostId;

        var excluded = context.ExcludedFiles
            .Where(e => e.LibraryId == postFile.LibraryId && e.RelativePath == postFile.RelativePath);
        context.ExcludedFiles.RemoveRange(excluded);
        context.PostFiles.Remove(postFile);
        await context.SaveChangesAsync(CancellationToken.None);

        var hasRemainingFiles = await context.PostFiles.AnyAsync(pf => pf.PostId == affectedPostId, CancellationToken.None);
        if (!hasRemainingFiles)
        {
            var post = await context.Posts.FindAsync([affectedPostId], CancellationToken.None);
            if (post != null)
            {
                context.Posts.Remove(post);
                await context.SaveChangesAsync(CancellationToken.None);
                await postRelationService.DeleteLeftoverVariantGroupsAsync(CancellationToken.None);
            }
        }
        else
        {
            await folderTaggingService.SyncPostFolderTagsAsync(context, [affectedPostId], CancellationToken.None);
            await context.SaveChangesAsync(CancellationToken.None);
        }

        await transaction.CommitAsync(CancellationToken.None);
        return new Ok();
    }

    public async Task<Result> UnexcludeFileAsync(int excludedFileId)
    {
        var entry = await context.ExcludedFiles.FindAsync(new object[] { excludedFileId });
        if (entry == null)
        {
            return Error.NotFound("Excluded file not found.");
        }

        context.ExcludedFiles.Remove(entry);
        await context.SaveChangesAsync();
        return new Ok();
    }

    public async Task<int> UnexcludeAllFilesAsync(CancellationToken cancellationToken = default)
    {
        return await context.ExcludedFiles.ExecuteDeleteAsync(cancellationToken);
    }

    private void MergeMetadata(Post keptPost, IReadOnlyCollection<Post> removedPosts)
    {
        var tagAssignments = keptPost.PostTags.Select(pt => (pt.TagId, pt.Source)).ToHashSet();
        var sourceUrls = keptPost.Sources.Select(s => s.Url).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nextSourceOrder = keptPost.Sources.Count > 0 ? keptPost.Sources.Max(s => s.Order) + 1 : 0;

        foreach (var post in removedPosts)
        {
            keptPost.IsFavorite |= post.IsFavorite;

            if (post.RatingSource is { } ratingSource && (keptPost.RatingSource == null || ratingSource > keptPost.RatingSource))
            {
                PostRatings.Apply(keptPost, post.Rating, ratingSource);
            }

            // Folder tags come from the kept post's own paths, implied tags from its other tags.
            foreach (var pt in post.PostTags.Where(pt => pt.Source is not (PostTagSource.Folder or PostTagSource.Implication)))
            {
                if (tagAssignments.Add((pt.TagId, pt.Source)))
                {
                    context.PostTags.Add(new PostTag { PostId = keptPost.Id, TagId = pt.TagId, Source = pt.Source });
                }
            }

            foreach (var source in post.Sources.OrderBy(s => s.Order))
            {
                if (sourceUrls.Add(source.Url))
                {
                    context.PostSources.Add(new PostSource { PostId = keptPost.Id, Url = source.Url, Order = nextSourceOrder++ });
                }
            }
        }
    }

    /// <summary>
    /// Removes the posts, either deleting their files or leaving them on disk as excluded.
    /// The variants of the removed posts become variants of <paramref name="replacementPostId"/>.
    /// </summary>
    private async Task<Result> RemovePostsAsync(IReadOnlyCollection<Post> posts, bool deleteFiles, int? replacementPostId = null)
    {
        if (deleteFiles && DeleteFilesFromDisk(posts) is Error error)
        {
            return error;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken.None);

        if (replacementPostId is { } postId && posts.Any(p => p.VariantGroupId != null))
        {
            await postRelationService.JoinVariantGroupsAsync([postId, .. posts.Select(p => p.Id)], CancellationToken.None);
        }

        foreach (var post in posts)
        {
            if (deleteFiles)
            {
                foreach (var file in post.PostFiles)
                {
                    context.ExcludedFiles.RemoveRange(context.ExcludedFiles
                        .Where(e => e.LibraryId == file.LibraryId && e.RelativePath == file.RelativePath));
                }
            }
            else
            {
                await AddExclusionsForPostAsync(post, CancellationToken.None);
            }
        }

        context.Posts.RemoveRange(posts);
        await context.SaveChangesAsync(CancellationToken.None);
        await postRelationService.DeleteLeftoverVariantGroupsAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        return new Ok();
    }

    private static Result DeleteFilesFromDisk(IReadOnlyCollection<Post> posts)
    {
        var fullPaths = new List<string>();
        foreach (var file in posts.SelectMany(p => p.PostFiles))
        {
            if (!SafeSubpathResolver.TryResolve(file.Library.Path, file.RelativePath, out var fullPath))
            {
                return Error.InvalidInput("Invalid file path.");
            }

            fullPaths.Add(fullPath);
        }

        try
        {
            foreach (var fullPath in fullPaths.Where(File.Exists))
            {
                File.Delete(fullPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Error.Conflict($"Failed to delete file from disk: {ex.Message}");
        }

        return new Ok();
    }

    private async Task AddExclusionsForPostAsync(Post post, CancellationToken cancellationToken = default)
    {
        foreach (var file in post.PostFiles)
        {
            var alreadyExcluded = await context.ExcludedFiles.AnyAsync(
                e => e.LibraryId == file.LibraryId && e.RelativePath == file.RelativePath,
                cancellationToken);

            if (alreadyExcluded)
            {
                continue;
            }

            context.ExcludedFiles.Add(new ExcludedFile
            {
                LibraryId = file.LibraryId,
                RelativePath = file.RelativePath,
                ContentHash = post.ContentHash,
                ExcludedDate = DateTime.UtcNow,
                Reason = "duplicate_resolution"
            });
        }
    }
}
