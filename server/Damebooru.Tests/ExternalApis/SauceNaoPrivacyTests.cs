using System.Buffers.Binary;
using System.Drawing;
using System.IO.Compression;
using System.IO.Hashing;
using System.Net;
using System.Text;
using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing;
using Damebooru.Processing.Infrastructure.External.SauceNao;
using Damebooru.Processing.Services.AutoTagging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PhotoSauce.MagicScaler;
using PhotoSauce.MagicScaler.Transforms;

namespace Damebooru.Tests;

public sealed class SauceNaoPrivacyTests
{
    static SauceNaoPrivacyTests()
    {
        new ServiceCollection().AddDamebooruProcessing(new DamebooruConfig());
    }

    [Fact]
    public async Task PrivacyPreparer_NonSquareColorImage_ProducesFullRangeGrayscale256PngWith8x8Blocks()
    {
        await using var sourcePng = CreateRgbPng(width: 160, height: 80, (x, y) =>
        {
            if (x < 80 && y < 40) return (0, 0, 0);
            if (x >= 80 && y < 40) return (255, 255, 255);
            if (x < 80) return (220, 40, 20);
            return (30, 180, 240);
        });

        await using var prepared = await SauceNaoPrivacyImagePreparer.PrepareAsync(sourcePng, "sample.jpg", CancellationToken.None);

        Assert.Equal("image/png", prepared.ContentType);
        Assert.Equal("sample.png", prepared.FileName);

        var bytes = ((MemoryStream)prepared.Stream).ToArray();
        Assert.True(bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));

        prepared.Stream.Position = 0;
        var frame = ImageFileInfo.Load(prepared.Stream).Frames[0];
        Assert.Equal((256, 256), (frame.Width, frame.Height));

        prepared.Stream.Position = 0;
        var pixels = ReadPreparedPixels(prepared.Stream);

        byte minVal = 255;
        byte maxVal = 0;
        for (var y = 0; y < 256; y++)
        {
            for (var x = 0; x < 256; x++)
            {
                var i = ((y * 256) + x) * 3;
                var b = pixels[i];
                var g = pixels[i + 1];
                var r = pixels[i + 2];
                Assert.Equal(r, g);
                Assert.Equal(g, b);
                minVal = Math.Min(minVal, r);
                maxVal = Math.Max(maxVal, r);
            }
        }

        Assert.Equal(0, minVal);
        Assert.Equal(255, maxVal);

        for (var by = 0; by < 32; by++)
        {
            for (var bx = 0; bx < 32; bx++)
            {
                var expected = pixels[(((by * 8) * 256) + (bx * 8)) * 3];
                for (var dy = 0; dy < 8; dy++)
                {
                    for (var dx = 0; dx < 8; dx++)
                    {
                        var actual = pixels[((((by * 8) + dy) * 256) + ((bx * 8) + dx)) * 3];
                        Assert.Equal(expected, actual);
                    }
                }
            }
        }
    }

    [Fact]
    public async Task PrivacyPreparer_WeightsRgbAndBoostsContrastAroundImageMean()
    {
        await using var source = CreateRgbPng(32, 32, (x, _) => x switch
        {
            < 8 => (255, 0, 0),
            < 16 => (0, 255, 0),
            < 24 => (0, 0, 255),
            _ => (0, 0, 0),
        });

        await using var prepared = await SauceNaoPrivacyImagePreparer.PrepareAsync(source, "colors.png", CancellationToken.None);
        var pixels = ReadPreparedPixels(prepared.Stream);

        // The four luma values are 76, 150, 29 and 0 before contrast, with a mean of 63.75.
        Assert.Equal(77, pixels[32 * 3]);
        Assert.Equal(159, pixels[96 * 3]);
        Assert.Equal(26, pixels[160 * 3]);
        Assert.Equal(0, pixels[224 * 3]);
    }

    [Fact]
    public async Task PrivacyPreparer_AveragesBlackAndWhiteInEncodedSpace()
    {
        await using var source = CreateRgbPng(256, 256, (x, y) =>
        {
            var value = (byte)(((x + y) % 2) * 255);
            return (value, value, value);
        });
        await using var prepared = await SauceNaoPrivacyImagePreparer.PrepareAsync(source, "checker.png", CancellationToken.None);
        var pixels = ReadPreparedPixels(prepared.Stream);

        Assert.InRange(pixels[(128 * 256 + 128) * 3], 126, 129);
    }

    private static byte[] ReadPreparedPixels(Stream stream)
    {
        using var pipeline = MagicImageProcessor.BuildPipeline(stream, new ProcessImageSettings { Sharpen = false });
        pipeline.AddTransform(new FormatConversionTransform(PixelFormats.Bgr24bpp));
        var pixels = new byte[256 * 256 * 3];
        pipeline.PixelSource.CopyPixels(new Rectangle(0, 0, 256, 256), 256 * 3, pixels);
        return pixels;
    }

    [Fact]
    public async Task DiscoverySettingsService_PrivacyPreview_ReturnsPngAndRejectsInvalidInput()
    {
        var service = new AutoTagDiscoverySettingsService(null!);

        await using var sourcePng = CreateRgbPng(width: 64, height: 64, (x, y) => ((byte)(x * 4), (byte)(y * 4), 128));
        var png = ResultAssert.Success(await service.PrepareSauceNaoPrivacyPreviewAsync(sourcePng, "test.png", CancellationToken.None));

        Assert.True(png.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));

        await using var invalid = new MemoryStream("not an image"u8.ToArray());
        var failure = ResultAssert.Failure(await service.PrepareSauceNaoPrivacyPreviewAsync(invalid, "bad.txt", CancellationToken.None));

        Assert.Equal(Damebooru.Core.Results.OperationError.InvalidInput, failure.Kind);
    }

    [Fact]
    public async Task SauceNaoClient_PrivacyMode_Uploads256PngAndUsesProvidedMinSim()
    {
        var handler = new CapturingHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"header":{"status":0,"results_requested":10,"results_returned":0},"results":[]}""", Encoding.UTF8, "application/json"),
        });

        var client = new SauceNaoClient(
            new HttpClient(handler) { BaseAddress = new Uri("https://saucenao.test") },
            new DamebooruConfig { ExternalApis = { SauceNao = { ApiKey = "test-key", MinimumSimilarity = 75m } } },
            new SauceNaoRateCoordinator(),
            NullLogger<SauceNaoClient>.Instance);

        await using var sourcePng = CreateRgbPng(width: 64, height: 48, (_, _) => (120, 60, 200));
        await client.SearchAsync(
            sourcePng,
            "photo.jpg",
            "image/jpeg",
            new SauceNaoSearchOptions(PrivacyMode: true, MinimumSimilarity: 65m));

        Assert.NotNull(handler.RequestUri);
        Assert.Contains("minsim=65", handler.RequestUri!.Query);
        Assert.Equal("image/png", handler.UploadedContentType);
        Assert.Equal("photo.png", handler.UploadedFileName);
        Assert.NotNull(handler.UploadedBytes);
        using var uploaded = new MemoryStream(handler.UploadedBytes!);
        var frame = ImageFileInfo.Load(uploaded).Frames[0];
        Assert.Equal((256, 256), (frame.Width, frame.Height));
    }

    [Fact]
    public async Task SauceNaoDiscoveryClient_PrivacyMode_LowersThresholdBy15AndPassesPrivacyOption()
    {
        var fakeClient = new FakeSauceNaoClient(
        [
            new SauceNaoMatch(63m, [], DanbooruPostId: 1001, GelbooruPostId: null, PixivPostId: null),
            new SauceNaoMatch(59m, [], DanbooruPostId: 1002, GelbooruPostId: null, PixivPostId: null),
        ]);
        var config = new DamebooruConfig { ExternalApis = { SauceNao = { MinimumSimilarity = 75m } } };
        var discovery = new SauceNaoDiscoveryClient(fakeClient, config);

        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(tempFile, [0x01, 0x02]);

            var normalResult = await discovery.DiscoverAsync(new PostDiscoveryContext(1, "img.png", "image/png", tempFile, null, SauceNaoPrivacyMode: false));
            Assert.NotNull(fakeClient.LastOptions);
            Assert.False(fakeClient.LastOptions!.PrivacyMode);
            Assert.Equal(75m, fakeClient.LastOptions.MinimumSimilarity);
            Assert.Empty(normalResult.Matches);

            var privacyResult = await discovery.DiscoverAsync(new PostDiscoveryContext(1, "img.png", "image/png", tempFile, null, SauceNaoPrivacyMode: true));
            Assert.True(fakeClient.LastOptions!.PrivacyMode);
            Assert.Equal(60m, fakeClient.LastOptions.MinimumSimilarity);
            var match = Assert.Single(privacyResult.Matches);
            Assert.Equal("https://danbooru.donmai.us/posts/1001", match.Url);
            Assert.Equal(63m, match.Score);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task AutoTagScanService_RecordsSauceNaoPrivacyModeUsedForDiscovery()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var dbOptions = new DbContextOptionsBuilder<DamebooruDbContext>().UseSqlite(connection).Options;
        await using var db = new DamebooruDbContext(dbOptions);
        await db.Database.EnsureCreatedAsync();

        var tempDir = Path.Combine(Path.GetTempPath(), $"damebooru-privacy-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var filePath = Path.Combine(tempDir, "img.png");
            await File.WriteAllBytesAsync(filePath, [0x01, 0x02]);

            var library = new Library { Name = "Test", Path = tempDir };
            db.Libraries.Add(library);
            await db.SaveChangesAsync();

            var post = new Post
            {
                ContentHash = "hash-1",
                ContentType = "image/png",
                SizeBytes = 2,
                ImportDate = DateTime.UtcNow,
                FileModifiedDate = DateTime.UtcNow,
                PostFiles = [new PostFile { LibraryId = library.Id, RelativePath = "img.png", FileModifiedDate = DateTime.UtcNow }],
            };
            db.Posts.Add(post);
            await db.SaveChangesAsync();

            var settingsService = new AutoTagDiscoverySettingsService(db);
            var settings = await settingsService.GetAsync();
            settings.SauceNaoEnabled = true;
            settings.SauceNaoPrivacyMode = true;
            settings.IqdbEnabled = false;
            settings.DanbooruEnabled = false;
            settings.GelbooruEnabled = false;
            ResultAssert.Success(await settingsService.UpdateAsync(settings));

            var capturingDiscovery = new CapturingDiscoveryClient();
            var scanService = new AutoTagScanService(
                db,
                [capturingDiscovery],
                [],
                settingsService,
                new StubMediaFileProcessor(),
                new DamebooruConfig { ExternalApis = { SauceNao = { MinimumSimilarity = 75m } } },
                NullLogger<AutoTagScanService>.Instance);

            ResultAssert.Success(await scanService.ScanPostAsync(post.Id));

            Assert.True(capturingDiscovery.LastContext?.SauceNaoPrivacyMode);
            var scan = await db.PostAutoTagScans.AsNoTracking().SingleAsync(s => s.PostId == post.Id);
            Assert.True(scan.SauceNaoPrivacyMode);

            // Toggling privacy mode off must not reset an existing scan.
            settings.SauceNaoPrivacyMode = false;
            ResultAssert.Success(await settingsService.UpdateAsync(settings));

            ResultAssert.Success(await scanService.ScanPostAsync(post.Id));
            Assert.Equal(1, capturingDiscovery.Calls);
            scan = await db.PostAutoTagScans.AsNoTracking().SingleAsync(s => s.PostId == post.Id);
            Assert.True(scan.SauceNaoPrivacyMode);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class CapturingDiscoveryClient : IExternalPostDiscoveryClient
    {
        public AutoTagProvider Provider => AutoTagProvider.SauceNao;
        public int Calls { get; private set; }
        public PostDiscoveryContext? LastContext { get; private set; }

        public Task<ExternalDiscoveryResult> DiscoverAsync(PostDiscoveryContext context, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastContext = context;
            return Task.FromResult(new ExternalDiscoveryResult([]));
        }
    }

    private sealed class FakeSauceNaoClient(IReadOnlyList<SauceNaoMatch> matches) : ISauceNaoClient
    {
        public SauceNaoSearchOptions? LastOptions { get; private set; }

        public Task<SauceNaoSearchResult> SearchAsync(
            Stream fileStream,
            string fileName,
            string? contentType = null,
            SauceNaoSearchOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            return Task.FromResult(new SauceNaoSearchResult(0, matches));
        }
    }

    private sealed class CapturingHttpMessageHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public string? UploadedContentType { get; private set; }
        public string? UploadedFileName { get; private set; }
        public byte[]? UploadedBytes { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            if (request.Content is MultipartFormDataContent multipart)
            {
                var filePart = multipart.First();
                UploadedContentType = filePart.Headers.ContentType?.MediaType;
                UploadedFileName = filePart.Headers.ContentDisposition?.FileName?.Trim('"');
                UploadedBytes = await filePart.ReadAsByteArrayAsync(cancellationToken);
            }

            return response;
        }
    }

    private static MemoryStream CreateRgbPng(int width, int height, Func<int, int, (byte R, byte G, byte B)> pixelAt)
    {
        var stride = (width * 3) + 1;
        var raw = new byte[height * stride];
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * stride;
            raw[rowStart] = 0;
            for (var x = 0; x < width; x++)
            {
                var (r, g, b) = pixelAt(x, y);
                var offset = rowStart + 1 + (x * 3);
                raw[offset] = r;
                raw[offset + 1] = g;
                raw[offset + 2] = b;
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bit depth
        header[9] = 2; // RGB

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

        var typeAndData = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        output.Write(typeAndData);

        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32.HashToUInt32(typeAndData));
        output.Write(crc);
    }
}
