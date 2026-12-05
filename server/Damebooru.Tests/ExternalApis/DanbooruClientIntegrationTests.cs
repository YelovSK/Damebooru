using Damebooru.Core.Interfaces;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Xunit.Abstractions;

namespace Damebooru.Tests;

public sealed class DanbooruClientIntegrationTests(ITestOutputHelper output)
{
    private const long SamplePostId = 10342182;
    private const string SampleImageUrl = "https://cdn.donmai.us/original/80/ed/__frieren_sousou_no_frieren_drawn_by_khyle__80ed1d55cff5989b83ddf24409b15933.jpg";

    [LiveApiFact]
    public async Task GetPostDetailsAsync_returns_live_post_details()
    {
        var settings = ExternalApiTestSettings.Load();
        var client = ExternalApiTestClientFactory.CreateClient<IDanbooruClient>(settings.Config);
        var result = await client.GetPostDetailsAsync(SamplePostId);

        Assert.NotNull(result);
        Assert.Equal(AutoTagProvider.Danbooru, result!.Provider);
        Assert.Equal(SamplePostId, result.PostId);
        Assert.StartsWith("https://danbooru.donmai.us/posts/", result.CanonicalUrl, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(result.Tags);
    }

    [LiveApiFact]
    public async Task DiscoverAsync_finds_an_image_by_its_iqdb_hash()
    {
        var settings = ExternalApiTestSettings.Load();
        var client = ExternalApiTestClientFactory.CreateClient<IDanbooruClient>(settings.Config);

        var filePath = Path.Combine(Path.GetTempPath(), $"damebooru-iqdb-{Guid.NewGuid():N}.jpg");
        try
        {
            using (var httpClient = new HttpClient())
            {
                httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Damebooru-Test/1.0");
                await File.WriteAllBytesAsync(filePath, await httpClient.GetByteArrayAsync(SampleImageUrl));
            }

            var context = new PostDiscoveryContext(1, "sample.jpg", "image/jpeg", filePath, "", Md5Hash: null);
            var result = await client.DiscoverAsync(context);

            foreach (var match in result.Matches)
            {
                output.WriteLine($"{match.Score} {match.Url}");
            }

            Assert.Contains(result.Matches, match => match.Score >= 90m);
        }
        finally
        {
            File.Delete(filePath);
        }
    }
}
