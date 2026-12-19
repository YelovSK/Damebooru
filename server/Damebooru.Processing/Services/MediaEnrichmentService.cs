using Damebooru.Core;
using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Paths;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Services;

/// <summary>
/// A post's content, read from any one of its files; all of them hold the same bytes.
/// </summary>
public sealed record PostEnrichmentTarget(
    int PostId,
    string ContentHash,
    string FullPath);

public class MediaEnrichmentService(
    IMediaFileProcessor mediaFileProcessor,
    ISimilarityService similarityService,
    GeneratedImagePaths paths,
    ILogger<MediaEnrichmentService> logger)
{
    /// <summary>
    /// Fills in whatever media data the tracked post is still missing, read from one of its files; the caller saves.
    /// Failures are logged and left for the missing-mode jobs.
    /// </summary>
    public async Task EnrichAsync(Post post, string fullPath, CancellationToken cancellationToken)
    {
        var target = new PostEnrichmentTarget(post.Id, post.ContentHash, fullPath);

        if (post.Width == null)
        {
            await TryAsync("metadata", async () =>
            {
                var metadata = await ExtractMetadataAsync(target, cancellationToken);
                post.Width = metadata.Width;
                post.Height = metadata.Height;
            });
        }

        if (string.IsNullOrEmpty(post.PdqHash256))
        {
            await TryAsync("similarity", async () => post.PdqHash256 = await ComputeSimilarityAsync(target, cancellationToken));
        }

        if (!HasGeneratedImages(target))
        {
            await TryAsync("thumbnail/preview", () => GenerateImagesAsync(target, cancellationToken));
        }

        async Task TryAsync(string what, Func<Task> step)
        {
            try
            {
                await step();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Failed to enrich {What} for post {Id}: {Path}", what, post.Id, fullPath);
            }
        }
    }

    public bool HasGeneratedImages(PostEnrichmentTarget target)
        => File.Exists(GetPreviewPath(target)) && File.Exists(GetThumbnailPath(target));

    public HashSet<string> GetContentHashesWithGeneratedImages()
    {
        var hashes = ListGeneratedImageContentHashes(paths.Previews);
        hashes.IntersectWith(ListGeneratedImageContentHashes(Path.Combine(paths.Thumbnails, MediaPaths.ThumbnailSizeSegment)));
        return hashes;
    }

    public Task GenerateImagesAsync(PostEnrichmentTarget target, CancellationToken cancellationToken)
        => mediaFileProcessor.GenerateImagesAsync(target.FullPath, GetPreviewPath(target), GetThumbnailPath(target), cancellationToken);

    public async Task<MediaMetadata> ExtractMetadataAsync(PostEnrichmentTarget target, CancellationToken cancellationToken)
    {
        var metadata = await mediaFileProcessor.GetMetadataAsync(target.FullPath, cancellationToken);
        if (metadata.Width <= 0 || metadata.Height <= 0)
        {
            throw new InvalidOperationException(
                $"Metadata extraction produced invalid dimensions for post {target.PostId}: {target.FullPath} ({metadata.Width}x{metadata.Height})");
        }

        return metadata;
    }

    public async Task<string?> ComputeSimilarityAsync(PostEnrichmentTarget target, CancellationToken cancellationToken)
    {
        if (!SupportedMedia.IsImage(Path.GetExtension(target.FullPath)))
        {
            return null;
        }

        var hashes = await similarityService.ComputeHashesAsync(target.FullPath, cancellationToken);
        return hashes.PdqHash256;
    }

    private static HashSet<string> ListGeneratedImageContentHashes(string directory)
        => Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, MediaPaths.GeneratedImageGlobPattern)
                .Select(file => Path.GetFileNameWithoutExtension(file))
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private string GetPreviewPath(PostEnrichmentTarget target)
        => MediaPaths.GetPreviewFilePath(paths.Previews, target.ContentHash);

    private string GetThumbnailPath(PostEnrichmentTarget target)
        => MediaPaths.GetThumbnailFilePath(paths.Thumbnails, target.ContentHash);
}
