using PhotoSauce.MagicScaler;
using PhotoSauce.MagicScaler.Transforms;
using System.Drawing;
using System.Text;

namespace Damebooru.Processing.Infrastructure;

/// <summary>
/// Computes the "iqdb_..." hash that Danbooru's IQDB (github.com/danbooru/iqdb) accepts in place of an uploaded image:
/// a Haar wavelet signature (Jacobs, Finkelstein, Salesin, "Fast Multiresolution Image Querying").
/// IQDB resizes with libgd, so the result is close to, not identical with, the hash IQDB computes itself.
/// </summary>
internal static class IqdbHash
{
    private const int Size = 128;
    private const int PixelCount = Size * Size;
    private const int CoefficientCount = 40;

    public static async Task<string> ComputeAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var (y, i, q) = await Task.Run(() => DecodeYiq(filePath), cancellationToken);
        var channels = new[] { y, i, q };

        var averages = new double[3];
        var signature = new short[3][];
        for (var c = 0; c < 3; c++)
        {
            Haar2D(channels[c]);
            averages[c] = channels[c][0] / (256 * 128);
            signature[c] = LargestCoefficients(channels[c]);
        }

        return Format(averages, signature);
    }

    internal static string Format(double[] averages, short[][] signature)
    {
        var builder = new StringBuilder("iqdb_", 5 + (3 * 16) + (3 * CoefficientCount * 4));
        foreach (var average in averages)
        {
            builder.Append(BitConverter.DoubleToInt64Bits(average).ToString("x16"));
        }

        foreach (var channel in signature)
        {
            foreach (var index in channel.Order())
            {
                builder.Append(((ushort)index).ToString("x4"));
            }
        }

        return builder.ToString();
    }

    private static (double[] Y, double[] I, double[] Q) DecodeYiq(string filePath)
    {
        // IQDB stretches to a square, and averages in sRGB like libgd does, not in linear light.
        var settings = new ProcessImageSettings
        {
            Width = Size,
            Height = Size,
            ResizeMode = CropScaleMode.Stretch,
            BlendingMode = GammaMode.Companded,
            MatteColor = Color.White,
        };

        using var pipeline = MagicImageProcessor.BuildPipeline(filePath, settings);
        pipeline.AddTransform(new FormatConversionTransform(PixelFormats.Bgr24bpp));

        var source = pipeline.PixelSource;
        if (source.Width != Size || source.Height != Size)
        {
            throw new InvalidOperationException($"Expected a {Size}x{Size} image, got {source.Width}x{source.Height}.");
        }

        var pixels = new byte[PixelCount * 3];
        source.CopyPixels(new Rectangle(0, 0, Size, Size), Size * 3, pixels);

        var y = new double[PixelCount];
        var i = new double[PixelCount];
        var q = new double[PixelCount];
        for (var p = 0; p < PixelCount; p++)
        {
            double b = pixels[p * 3];
            double g = pixels[(p * 3) + 1];
            double r = pixels[(p * 3) + 2];
            y[p] = (0.299 * r) + (0.587 * g) + (0.114 * b);
            i[p] = (0.596 * r) - (0.275 * g) - (0.321 * b);
            q[p] = (0.212 * r) - (0.523 * g) + (0.311 * b);
        }

        return (y, i, q);
    }

    // IQDB's unnormalized Haar transform, including its 0.7071 approximation of 1/sqrt(2).
    private static void Haar2D(double[] a)
    {
        var t = new double[Size / 2];

        for (var row = 0; row < PixelCount; row += Size)
        {
            Haar1D(a, t, row, 1);
        }

        for (var column = 0; column < Size; column++)
        {
            Haar1D(a, t, column, Size);
        }
    }

    private static void Haar1D(double[] a, double[] t, int start, int stride)
    {
        var c = 1.0;
        for (var h = Size; h > 1; h /= 2)
        {
            var half = h / 2;
            c *= 0.7071;
            for (var k = 0; k < half; k++)
            {
                var even = a[start + (2 * k * stride)];
                var odd = a[start + (((2 * k) + 1) * stride)];
                t[k] = (even - odd) * c;
                a[start + (k * stride)] = even + odd;
            }

            for (var k = 0; k < half; k++)
            {
                a[start + ((half + k) * stride)] = t[k];
            }
        }

        a[start] *= c;
    }

    // The largest coefficients by magnitude, excluding DC, as indices negated for non-positive values.
    private static short[] LargestCoefficients(double[] coefficients)
        => Enumerable.Range(1, PixelCount - 1)
            .OrderByDescending(index => Math.Abs(coefficients[index]))
            .ThenBy(index => index)
            .Take(CoefficientCount)
            .Select(index => (short)(coefficients[index] > 0 ? index : -index))
            .ToArray();
}
