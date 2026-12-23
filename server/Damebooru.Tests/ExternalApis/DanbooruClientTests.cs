using System.Net;
using System.Text;
using Damebooru.Core.Config;
using Damebooru.Core.External;
using Damebooru.Processing.Infrastructure.External.Danbooru;

namespace Damebooru.Tests;

public sealed class DanbooruClientTests : IDisposable
{
    private readonly string _imagePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");

    [Fact]
    public async Task DiscoverAsync_ExactFile_DoesNotSearchBySimilarity()
    {
        var handler = new StubHandler("""[{"id":5}]""", "[]");

        var result = await DiscoverAsync(handler);

        Assert.Equal(100m, Assert.Single(result.Matches).Score);
        Assert.Equal("/posts.json", Assert.Single(handler.Paths));
    }

    [Fact]
    public async Task DiscoverAsync_UnknownFile_FallsBackToSimilarity()
    {
        var handler = new StubHandler("[]", """[{"post_id":7,"score":90}]""");

        var result = await DiscoverAsync(handler);

        Assert.Equal("https://danbooru.donmai.us/posts/7", Assert.Single(result.Matches).Url);
        Assert.Equal(["/posts.json", "/iqdb_queries.json"], handler.Paths);
    }

    private async Task<ExternalDiscoveryResult> DiscoverAsync(StubHandler handler)
    {
        await File.WriteAllBytesAsync(_imagePath, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        var client = new DanbooruClient(new HttpClient(handler) { BaseAddress = new Uri("https://danbooru.test") }, new DamebooruConfig());
        return await client.DiscoverAsync(new PostDiscoveryContext(1, "a.mp4", "image/png", _imagePath, "md5"));
    }

    public void Dispose() => File.Delete(_imagePath);

    private sealed class StubHandler(string postsJson, string similarityJson) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(path == "/posts.json" ? postsJson : similarityJson, Encoding.UTF8, "application/json"),
            });
        }
    }
}
