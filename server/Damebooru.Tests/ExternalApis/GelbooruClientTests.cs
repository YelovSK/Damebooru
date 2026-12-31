using System.Net;
using System.Text;
using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Processing.Infrastructure.External.Gelbooru;

namespace Damebooru.Tests;

public sealed class GelbooruClientTests
{
    [Fact]
    public async Task GetPostDetailsAsync_DecodesHtmlInText()
    {
        var handler = new StubHandler(
            """{"post":[{"id":5,"tags":"1girl it&#039;s_mygo","source":"https://pixiv.example/a?mode=medium&amp;id=1"}]}""",
            """{"tag":[{"name":"1girl","type":0},{"name":"it&#039;s_mygo","type":3}]}""");
        var client = new GelbooruClient(new HttpClient(handler) { BaseAddress = new Uri("https://gelbooru.test") }, new DamebooruConfig());

        var details = await client.GetPostDetailsAsync(5);

        Assert.Equal([new("1girl", TagCategoryKind.General), new("it's_mygo", TagCategoryKind.Copyright)], details!.Tags);
        Assert.Equal(["https://pixiv.example/a?mode=medium&id=1"], details.SourceUrls);
        Assert.Contains("names=1girl it's_mygo", Uri.UnescapeDataString(handler.TagQuery!));
    }

    private sealed class StubHandler(string postJson, string tagJson) : HttpMessageHandler
    {
        public string? TagQuery { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = request.RequestUri!.Query;
            var isTagRequest = query.Contains("s=tag");
            if (isTagRequest)
            {
                TagQuery = query;
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(isTagRequest ? tagJson : postJson, Encoding.UTF8, "application/json"),
            });
        }
    }
}
