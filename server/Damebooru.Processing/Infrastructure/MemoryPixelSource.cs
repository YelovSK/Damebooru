using PhotoSauce.MagicScaler;

namespace Damebooru.Processing.Infrastructure;

internal sealed class MemoryPixelSource(byte[] pixels, Guid format, int width, int height, int bytesPerPixel)
    : BitmapPixelSource(format, width, height, width * bytesPerPixel)
{
    protected override ReadOnlySpan<byte> Span => pixels;
}
