using Damebooru.Core;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Paths;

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
    GeneratedImagePaths paths)
{
    public bool HasGeneratedImages(PostEnrichmentTarget target)
        => File.Exists(GetPreviewPath(target)) && File.Exists(GetThumbnailPath(target));

    public HashSet<string> GetContentHashesWithGeneratedImages()
    {
        var hashes = ListGeneratedImageContentHashes(paths.Previews);
        hashes.IntersectWith(ListGeneratedImageContentHashes(Path.Combine(paths.Thumbnails, MediaPaths.ThumbnailSizeSegment)));
        return hashes;
    }

    public async Task GenerateImagesAsync(PostEnrichmentTarget target, CancellationToken cancellationToken)
    {
        await mediaFileProcessor.GeneratePreviewAsync(target.FullPath, GetPreviewPath(target), MediaPaths.PreviewSize, cancellationToken);
        await mediaFileProcessor.GenerateThumbnailAsync(target.FullPath, GetThumbnailPath(target), MediaPaths.ThumbnailSize, cancellationToken);
    }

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
