using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using Damebooru.Core.Config;
using Damebooru.Processing;
using Damebooru.Processing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Damebooru.Tests;

public sealed class ImageHashServiceTests
{
    private const int Size = 64;

    static ImageHashServiceTests()
    {
        // Registers the image codecs the hasher relies on.
        new ServiceCollection().AddDamebooruProcessing(new DamebooruConfig());
    }

    [Fact]
    public async Task ComputeHashesAsync_TransparentImage_HashesLikeItsCopyFlattenedOnWhite()
    {
        var hasher = new ImageHashService();
        await using var transparent = CreatePng(colorType: 6, bytesPerPixel: 4, (x, y) => IsInk(x, y) ? [0, 0, 0, 255] : [0, 0, 0, 0]);
        await using var flattened = CreatePng(colorType: 0, bytesPerPixel: 1, (x, y) => IsInk(x, y) ? [0] : [255]);

        var transparentHash = await hasher.ComputeHashesAsync(transparent);
        var flattenedHash = await hasher.ComputeHashesAsync(flattened);

        Assert.Equal(flattenedHash.PdqHash256, transparentHash.PdqHash256);
    }

    private static bool IsInk(int x, int y) => (x / 8 + y / 16) % 2 == 0 || x == y;

    private static MemoryStream CreatePng(byte colorType, int bytesPerPixel, Func<int, int, byte[]> pixel)
    {
        var rowLength = Size * bytesPerPixel + 1;
        var raw = new byte[Size * rowLength];
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                pixel(x, y).CopyTo(raw, y * rowLength + 1 + x * bytesPerPixel);
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Size);
        header[8] = 8;
        header[9] = colorType;

        var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        png.Position = 0;
        return png;
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);

        var typeAndData = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        output.Write(typeAndData);

        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32.HashToUInt32(typeAndData));
        output.Write(crc);
    }
}
