using Damebooru.Core.Config;
using Damebooru.Processing;
using Damebooru.Processing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PhotoSauce.MagicScaler;

namespace Damebooru.Tests;

public sealed class MediaProcessorTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly MediaProcessor _processor = new(NullLogger<MediaProcessor>.Instance);

    static MediaProcessorTests() => new ServiceCollection().AddDamebooruProcessing(new DamebooruConfig());

    [Fact]
    public async Task FailedRebuildPreservesExistingPreview()
    {
        var source = Path.Combine(_root.FullName, "source.png");
        var preview = Path.Combine(_root.FullName, "preview.webp");
        await File.WriteAllBytesAsync(source, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        await _processor.GeneratePreviewAsync(source, preview, 400);
        Assert.Equal("image/webp", ImageFileInfo.Load(preview).MimeType);
        var original = await File.ReadAllBytesAsync(preview);

        await File.WriteAllBytesAsync(source, [1, 2, 3]);
        await Assert.ThrowsAnyAsync<Exception>(() => _processor.GeneratePreviewAsync(source, preview, 400));

        Assert.Equal(original, await File.ReadAllBytesAsync(preview));
        Assert.Equal(2, _root.GetFiles().Length);
    }

    public void Dispose() => _root.Delete(recursive: true);
}
