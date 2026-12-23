using Damebooru.Core.Config;
using Damebooru.Processing;
using Damebooru.Processing.Infrastructure;
using FFMpegCore;
using Microsoft.Extensions.DependencyInjection;
using PhotoSauce.MagicScaler;

namespace Damebooru.Tests;

public sealed class MediaProcessorTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly MediaProcessor _processor = new();

    static MediaProcessorTests() => new ServiceCollection().AddDamebooruProcessing(new DamebooruConfig());

    [Fact]
    public async Task VideoProducesFittedPreviewAndSquareThumbnail()
    {
        var source = Path.Combine(_root.FullName, "test video.mp4");
        var preview = Path.Combine(_root.FullName, "previews", "preview.webp");
        var thumbnail = Path.Combine(_root.FullName, "thumbnails", "thumbnail.webp");
        await FFMpegArguments
            .FromFileInput("testsrc2=size=640x480:duration=1", false, options => options.ForceFormat("lavfi"))
            .OutputToFile(source, true, options => options.WithCustomArgument("-c:v mpeg4"))
            .ProcessAsynchronously();

        await _processor.GenerateImagesAsync(source, preview, thumbnail);

        var fitted = Assert.Single(ImageFileInfo.Load(preview).Frames);
        var cropped = Assert.Single(ImageFileInfo.Load(thumbnail).Frames);
        Assert.Equal((400, 300), (fitted.Width, fitted.Height));
        Assert.Equal((200, 200), (cropped.Width, cropped.Height));
    }

    [Fact]
    public async Task RepresentativeFrameSkipsABlankOpening()
    {
        var source = Path.Combine(_root.FullName, "fade in.mp4");
        var frame = Path.Combine(_root.FullName, "frame.png");
        await FFMpegArguments
            .FromFileInput("testsrc2=size=640x480:duration=2,fade=in:0:10", false, options => options.ForceFormat("lavfi"))
            .OutputToFile(source, true, options => options.WithCustomArgument("-c:v mpeg4"))
            .ProcessAsynchronously();

        await _processor.ExtractRepresentativeFrameAsync(source, frame);

        var image = Assert.Single(ImageFileInfo.Load(frame).Frames);
        Assert.Equal((720, 540), (image.Width, image.Height));
        using var pipeline = MagicImageProcessor.BuildPipeline(frame, new ProcessImageSettings { Width = 1, Height = 1, ResizeMode = CropScaleMode.Stretch });
        var pixel = new byte[pipeline.PixelSource.Format == PixelFormats.Grey8bpp ? 1 : 4];
        pipeline.PixelSource.CopyPixels(new System.Drawing.Rectangle(0, 0, 1, 1), pixel.Length, pixel);
        Assert.Contains(pixel.Take(3), value => value > 50);
    }

    [Fact]
    public async Task FailedRebuildPreservesExistingImages()
    {
        var source = Path.Combine(_root.FullName, "source.png");
        var preview = Path.Combine(_root.FullName, "preview.webp");
        var thumbnail = Path.Combine(_root.FullName, "thumbnail.webp");
        await File.WriteAllBytesAsync(source, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        await _processor.GenerateImagesAsync(source, preview, thumbnail);
        Assert.Equal("image/webp", ImageFileInfo.Load(preview).MimeType);
        Assert.Equal("image/webp", ImageFileInfo.Load(thumbnail).MimeType);
        var originalPreview = await File.ReadAllBytesAsync(preview);
        var originalThumbnail = await File.ReadAllBytesAsync(thumbnail);

        await File.WriteAllBytesAsync(source, [1, 2, 3]);
        await Assert.ThrowsAnyAsync<Exception>(() => _processor.GenerateImagesAsync(source, preview, thumbnail));

        Assert.Equal(originalPreview, await File.ReadAllBytesAsync(preview));
        Assert.Equal(originalThumbnail, await File.ReadAllBytesAsync(thumbnail));
        Assert.Equal(3, _root.GetFiles().Length);
    }

    public void Dispose() => _root.Delete(recursive: true);
}
