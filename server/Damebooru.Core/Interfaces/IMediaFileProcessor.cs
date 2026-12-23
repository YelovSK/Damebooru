namespace Damebooru.Core.Interfaces;

public interface IMediaFileProcessor
{
    Task GenerateImagesAsync(string sourcePath, string previewPath, string thumbnailPath, CancellationToken cancellationToken = default);
    Task ExtractRepresentativeFrameAsync(string videoPath, string framePath, CancellationToken cancellationToken = default);
    Task<MediaMetadata> GetMetadataAsync(string filePath, CancellationToken cancellationToken = default);
}

public class MediaMetadata
{
    public int Width { get; set; }
    public int Height { get; set; }
}
