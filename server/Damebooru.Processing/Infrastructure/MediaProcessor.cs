using Damebooru.Core;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Paths;
using FFMpegCore;
using PhotoSauce.MagicScaler;
using PhotoSauce.NativeCodecs.Libjxl;
using PhotoSauce.NativeCodecs.Libpng;
using PhotoSauce.NativeCodecs.Libwebp;

namespace Damebooru.Processing.Infrastructure;

/// <summary>
/// Media processor using MagicScaler for images and FFmpeg for videos.
/// </summary>
public class MediaProcessor : IMediaFileProcessor
{
    private static readonly TimeSpan MinVideoCaptureTime = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaxVideoCaptureTime = TimeSpan.FromSeconds(10);

    public async Task GenerateImagesAsync(
        string sourcePath, string previewPath, string thumbnailPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(previewPath))!);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(thumbnailPath))!);

        var suffix = $".{Guid.NewGuid():N}.tmp";
        var preview = previewPath + suffix;
        var thumbnail = thumbnailPath + suffix;
        try
        {
            if (SupportedMedia.IsImage(Path.GetExtension(sourcePath)))
            {
                await Task.Run(() =>
                {
                    ResizeImage(sourcePath, preview, MediaPaths.PreviewSize, CropScaleMode.Max);
                    cancellationToken.ThrowIfCancellationRequested();
                    ResizeImage(sourcePath, thumbnail, MediaPaths.ThumbnailSize, CropScaleMode.Crop);
                }, cancellationToken);
            }
            else
            {
                await ExtractVideoFrameAsync(sourcePath, preview, thumbnail, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            EnsureDerivativeCreated(preview, sourcePath);
            EnsureDerivativeCreated(thumbnail, sourcePath);
            File.Move(preview, previewPath, overwrite: true);
            File.Move(thumbnail, thumbnailPath, overwrite: true);
        }
        catch
        {
            File.Delete(preview);
            File.Delete(thumbnail);
            throw;
        }
    }

    private static void ResizeImage(string sourcePath, string destinationPath, int size, CropScaleMode resizeMode)
    {
        var settings = new ProcessImageSettings
        {
            Width = size,
            Height = size,
            ResizeMode = resizeMode,
            DecoderOptions = GetSingleFrameDecoderOptions(Path.GetExtension(sourcePath)),
        };

        settings.TrySetEncoderFormat(MediaPaths.GeneratedImageContentType);
        MagicImageProcessor.ProcessImage(sourcePath, destinationPath, settings);
    }

    private static IDecoderOptions? GetSingleFrameDecoderOptions(string extension)
    {
        var firstFrame = 0..1;
        return extension.ToLowerInvariant() switch
        {
            ".gif" => new GifDecoderOptions(firstFrame, true),
            ".jxl" => new JxlDecoderOptions(firstFrame),
            ".png" => new PngDecoderOptions(firstFrame),
            ".tif" or ".tiff" => new TiffDecoderOptions(firstFrame),
            ".webp" => new WebpDecoderOptions(firstFrame, true, true),
            _ => null,
        };
    }

    private static async Task ExtractVideoFrameAsync(
        string sourcePath, string preview, string thumbnail, CancellationToken cancellationToken)
    {
        var analysis = await FFProbe.AnalyseAsync(sourcePath, null, cancellationToken);
        const int max = MediaPaths.PreviewSize;
        const int size = MediaPaths.ThumbnailSize;

        await FFMpegArguments
            .FromFileInput(sourcePath, true, options => options.Seek(GetVideoCaptureTime(analysis.Duration)))
            .MultiOutput(outputs => outputs
                .OutputToFile(preview, true, options => options
                    .WithCustomArgument($"-vf scale={max}:{max}:force_original_aspect_ratio=decrease")
                    .WithCustomArgument("-frames:v 1 -f webp"))
                .OutputToFile(thumbnail, true, options => options
                    .WithCustomArgument($"-vf scale={size}:{size}:force_original_aspect_ratio=increase,crop={size}:{size}")
                    .WithCustomArgument("-frames:v 1 -f webp")))
            .CancellableThrough(cancellationToken)
            .ProcessAsynchronously();
    }

    /// <summary>
    /// Saves the frame Danbooru would use as the video's thumbnail. Reverse image searches index videos by that thumbnail,
    /// so any other frame matches worse.
    /// </summary>
    public async Task ExtractRepresentativeFrameAsync(string videoPath, string framePath, CancellationToken cancellationToken = default)
    {
        // Same as Danbooru's FFmpeg#smart_video_preview!: the most representative of the first 300 frames, at 720px.
        const string filters = "scale=iw*sar:ih,scale=720:720:force_original_aspect_ratio=decrease:flags=lanczos,thumbnail=300";

        await FFMpegArguments
            .FromFileInput(videoPath)
            .OutputToFile(framePath, true, options => options
                .WithCustomArgument($"-vf {filters}")
                .WithCustomArgument("-frames:v 1"))
            .CancellableThrough(cancellationToken)
            .ProcessAsynchronously();
        EnsureDerivativeCreated(framePath, videoPath);
    }

    private static TimeSpan GetVideoCaptureTime(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        // Never seek at/after EOF.
        var safeUpperBound = duration - TimeSpan.FromMilliseconds(50);
        if (safeUpperBound <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        // Prefer a frame from ~20% into the video, bounded to avoid seeking too far.
        var preferred = TimeSpan.FromTicks((long)(duration.Ticks * 0.2));
        var clamped = preferred < MinVideoCaptureTime
            ? MinVideoCaptureTime
            : preferred > MaxVideoCaptureTime
                ? MaxVideoCaptureTime
                : preferred;

        return clamped > safeUpperBound ? safeUpperBound : clamped;
    }

    private static void EnsureDerivativeCreated(string destinationPath, string sourcePath)
    {
        if (!File.Exists(destinationPath))
        {
            throw new InvalidOperationException(
                $"Derived image generation completed but did not create output. Source: '{sourcePath}', Destination: '{destinationPath}'.");
        }

        var size = new FileInfo(destinationPath).Length;
        if (size <= 0)
        {
            throw new InvalidOperationException(
                $"Derived image generation created an empty output file. Source: '{sourcePath}', Destination: '{destinationPath}'.");
        }
    }

    public async Task<MediaMetadata> GetMetadataAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(filePath);
        if (SupportedMedia.IsImage(extension))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var info = await Task.Run(() => ImageFileInfo.Load(filePath), cancellationToken);
            var hasFrame = info.Frames.Count > 0;
            var frame = hasFrame ? info.Frames[0] : default;

            return new MediaMetadata
            {
                Width = hasFrame ? frame.Width : 0,
                Height = hasFrame ? frame.Height : 0,
            };
        }

        var analysis = await FFProbe.AnalyseAsync(filePath, null, cancellationToken);

        return new MediaMetadata
        {
            Width = analysis.PrimaryVideoStream?.Width ?? 0,
            Height = analysis.PrimaryVideoStream?.Height ?? 0,
        };
    }
}
