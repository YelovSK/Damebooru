using System.Drawing;
using Damebooru.Processing.Infrastructure.External.Shared;
using PhotoSauce.MagicScaler;
using PhotoSauce.MagicScaler.Transforms;

namespace Damebooru.Processing.Infrastructure.External.SauceNao;

internal static class SauceNaoPrivacyImagePreparer
{
    private const int DownscaleSize = 32;
    // SauceNAO rejects tiny images and hashes on a 256x256 square grid; nearest-neighbor avoids resampling blur.
    private const int UpscaleFactor = 8;
    private const int OutputSize = DownscaleSize * UpscaleFactor;

    public static async Task<PreparedUploadStream> PrepareAsync(
        Stream fileStream,
        string fileName,
        CancellationToken cancellationToken)
    {
        var resolvedFileName = string.IsNullOrWhiteSpace(fileName) ? "upload.png" : Path.ChangeExtension(fileName, ".png");
        var output = new MemoryStream();

        if (fileStream.CanSeek)
        {
            fileStream.Seek(0, SeekOrigin.Begin);
        }

        try
        {
            await Task.Run(() => EncodePrivacyPng(fileStream, output), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await output.DisposeAsync();
            throw new ImageUploadPreparationException("Image upload could not be prepared for privacy mode.", ex);
        }

        output.Seek(0, SeekOrigin.Begin);
        return new PreparedUploadStream(output, resolvedFileName, "image/png", ownsStream: true);
    }

    private static void EncodePrivacyPng(Stream input, Stream output)
    {
        var downscaleSettings = new ProcessImageSettings
        {
            Width = DownscaleSize,
            Height = DownscaleSize,
            ResizeMode = CropScaleMode.Stretch,
            Interpolation = InterpolationSettings.Lanczos,
            HybridMode = HybridScaleMode.Off,
            Sharpen = false,
            MatteColor = Color.White,
        };

        var gray32 = new byte[DownscaleSize * DownscaleSize];
        using (var pipeline = MagicImageProcessor.BuildPipeline(input, downscaleSettings))
        {
            pipeline.AddTransform(new FormatConversionTransform(PixelFormats.Grey8bpp));
            var source = pipeline.PixelSource;
            if (source.Width != DownscaleSize || source.Height != DownscaleSize)
            {
                throw new InvalidOperationException($"Expected a {DownscaleSize}x{DownscaleSize} image, got {source.Width}x{source.Height}.");
            }

            source.CopyPixels(new Rectangle(0, 0, DownscaleSize, DownscaleSize), DownscaleSize, gray32);
        }

        var upscaled = new byte[OutputSize * OutputSize];
        for (var y = 0; y < OutputSize; y++)
        {
            var srcRow = (y / UpscaleFactor) * DownscaleSize;
            var dstRow = y * OutputSize;
            for (var x = 0; x < OutputSize; x++)
            {
                upscaled[dstRow + x] = gray32[srcRow + (x / UpscaleFactor)];
            }
        }

        // Lossless 8-bit grayscale PNG (never JPEG): even tiny channel drift causes SauceNAO to match it as color and tank similarity.
        var encodeSettings = new ProcessImageSettings
        {
            Sharpen = false,
        };
        encodeSettings.TrySetEncoderFormat("image/png");

        var pixelSource = new Gray8PixelSource(upscaled, OutputSize, OutputSize);
        MagicImageProcessor.ProcessImage(pixelSource, output, encodeSettings);
    }

    private sealed class Gray8PixelSource(byte[] pixels, int width, int height) : IPixelSource
    {
        public Guid Format => PixelFormats.Grey8bpp;
        public int Width => width;
        public int Height => height;

        public void CopyPixels(Rectangle sourceArea, int cbStride, Span<byte> buffer)
        {
            for (var row = 0; row < sourceArea.Height; row++)
            {
                var srcOffset = ((sourceArea.Y + row) * width) + sourceArea.X;
                pixels.AsSpan(srcOffset, sourceArea.Width).CopyTo(buffer.Slice(row * cbStride, sourceArea.Width));
            }
        }
    }
}
