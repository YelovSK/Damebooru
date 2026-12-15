using System.Drawing;
using Damebooru.Processing.Infrastructure.External.Shared;
using PhotoSauce.MagicScaler;
using PhotoSauce.MagicScaler.Transforms;

namespace Damebooru.Processing.Infrastructure.External.SauceNao;

internal static class SauceNaoPrivacyImagePreparer
{
    private const int DownscaleSize = 32;
    private const int OutputSize = 256;
    private const double Contrast = 1.1;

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
        var pixels = DownscaleToGrayscale(input);
        var mean = pixels.Average(value => (double)value);
        for (var i = 0; i < pixels.Length; i++)
        {
            var adjusted = mean + Contrast * (pixels[i] - mean);
            pixels[i] = (byte)Math.Clamp(Math.Round(adjusted), 0, 255);
        }

        // Keep block edges sharp for matching without revealing any more source pixels.
        var settings = new ProcessImageSettings
        {
            Width = OutputSize,
            Height = OutputSize,
            Interpolation = InterpolationSettings.NearestNeighbor,
            BlendingMode = GammaMode.Companded,
            Sharpen = false,
        };
        settings.TrySetEncoderFormat("image/png");
        MagicImageProcessor.ProcessImage(new Gray8PixelSource(pixels), output, settings);
    }

    private static byte[] DownscaleToGrayscale(Stream input)
    {
        var settings = new ProcessImageSettings
        {
            Width = DownscaleSize,
            Height = DownscaleSize,
            ResizeMode = CropScaleMode.Stretch,
            BlendingMode = GammaMode.Companded,
            Interpolation = InterpolationSettings.Lanczos,
            HybridMode = HybridScaleMode.Off,
            Sharpen = false,
            MatteColor = Color.White,
        };

        using var pipeline = MagicImageProcessor.BuildPipeline(input, settings);
        pipeline.AddTransform(new FormatConversionTransform(PixelFormats.Bgr24bpp));
        var source = pipeline.PixelSource;
        if (source.Width != DownscaleSize || source.Height != DownscaleSize)
        {
            throw new InvalidOperationException($"Expected a {DownscaleSize}x{DownscaleSize} image, got {source.Width}x{source.Height}.");
        }

        Span<byte> bgr = stackalloc byte[DownscaleSize * DownscaleSize * 3];
        source.CopyPixels(new Rectangle(0, 0, DownscaleSize, DownscaleSize), DownscaleSize * 3, bgr);

        var gray = new byte[DownscaleSize * DownscaleSize];
        for (var i = 0; i < gray.Length; i++)
        {
            var b = bgr[i * 3];
            var g = bgr[i * 3 + 1];
            var r = bgr[i * 3 + 2];
            gray[i] = (byte)((299 * r + 587 * g + 114 * b + 500) / 1000);
        }

        return gray;
    }

    private sealed class Gray8PixelSource(byte[] pixels)
        : BitmapPixelSource(PixelFormats.Grey8bpp, DownscaleSize, DownscaleSize, DownscaleSize)
    {
        protected override ReadOnlySpan<byte> Span => pixels;
    }
}
