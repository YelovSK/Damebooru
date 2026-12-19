using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Processing.Infrastructure.External.Shared;
using Damebooru.Processing.Services;

namespace Damebooru.Processing.Infrastructure.External.Danbooru;

internal sealed partial class DanbooruClient : IDanbooruClient
{
    private const int SimilarityResultLimit = 5;

    private readonly HttpClient _httpClient;
    private readonly decimal _minimumSimilarity;

    public AutoTagProvider Provider => AutoTagProvider.Danbooru;

    public DanbooruClient(HttpClient httpClient, DamebooruConfig config)
    {
        _httpClient = httpClient;

        var apiConfig = config.ExternalApis.Danbooru;
        _minimumSimilarity = apiConfig.MinimumSimilarity;
        if (!string.IsNullOrWhiteSpace(apiConfig.Username) && !string.IsNullOrWhiteSpace(apiConfig.ApiKey))
        {
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{apiConfig.Username}:{apiConfig.ApiKey}"));
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        }
    }

    public async Task<ExternalPostDetails?> GetPostDetailsAsync(long postId, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync($"/posts/{postId}.json", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw ExternalProviderException.ForHttpStatus(
                Provider,
                $"Danbooru request failed with status code {(int)response.StatusCode}.",
                response.StatusCode);
        }

        var payload = await response.Content.ReadFromJsonAsync<DanbooruPostDto>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Danbooru returned an empty response.");

        var sourceUrls = ExternalUrlParser.ParseMany(payload.Source);
        var tags = new List<ExternalTagData>();
        tags.AddRange(ParseTags(payload.TagStringGeneral, TagCategoryKind.General));
        tags.AddRange(ParseTags(payload.TagStringArtist, TagCategoryKind.Artist));
        tags.AddRange(ParseTags(payload.TagStringCharacter, TagCategoryKind.Character));
        tags.AddRange(ParseTags(payload.TagStringCopyright, TagCategoryKind.Copyright));
        tags.AddRange(ParseTags(payload.TagStringMeta, TagCategoryKind.Meta));

        return new ExternalPostDetails(
            Provider,
            payload.Id,
            $"https://danbooru.donmai.us/posts/{payload.Id}",
            sourceUrls,
            tags,
            PostRatings.Parse(payload.Rating),
            payload is { ImageWidth: > 0, ImageHeight: > 0 }
                ? new ExternalPostFile(payload.ImageWidth.Value, payload.ImageHeight.Value, payload.FileSize, payload.FileUrl)
                : null);
    }

    public Task<HttpResponseMessage> GetFileAsync(string url, CancellationToken cancellationToken = default)
        => ExternalFileDownloader.GetAsync(_httpClient, Provider, url, cancellationToken);

    public ExternalPostReference? TryParseReference(string url, decimal score)
    {
        var match = DanbooruUrlRegex().Match(url);
        return match.Success && long.TryParse(match.Groups[1].Value, out var postId)
            ? new ExternalPostReference(Provider, postId, $"https://danbooru.donmai.us/posts/{postId}", score)
            : null;
    }

    public async Task<ExternalDiscoveryResult> DiscoverAsync(PostDiscoveryContext context, CancellationToken cancellationToken = default)
    {
        var iqdbHash = await TryComputeIqdbHashAsync(context, cancellationToken);
        return iqdbHash != null
            ? await DiscoverBySimilarityAsync(iqdbHash, cancellationToken)
            : await DiscoverByMd5Async(context.Md5Hash, cancellationToken);
    }

    // Anything that doesn't decode as an image (videos, mostly) can still match by md5.
    private static async Task<string?> TryComputeIqdbHashAsync(PostDiscoveryContext context, CancellationToken cancellationToken)
    {
        if (!context.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return await IqdbHash.ComputeAsync(context.FilePath, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<ExternalDiscoveryResult> DiscoverBySimilarityAsync(string iqdbHash, CancellationToken cancellationToken)
    {
        var similarity = _minimumSimilarity.ToString(CultureInfo.InvariantCulture);
        using var response = await _httpClient.GetAsync(
            $"/iqdb_queries.json?hash={iqdbHash}&limit={SimilarityResultLimit}&similarity={similarity}",
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw ExternalProviderException.ForHttpStatus(
                Provider,
                $"Danbooru similarity discovery failed with status code {(int)response.StatusCode}.",
                response.StatusCode);
        }

        var payload = await response.Content.ReadFromJsonAsync<List<DanbooruIqdbMatchDto>>(cancellationToken: cancellationToken) ?? [];
        var matches = payload
            .Where(match => match.Score >= _minimumSimilarity)
            .OrderByDescending(match => match.Score)
            .Select(match => new DiscoveredUrlMatch($"https://danbooru.donmai.us/posts/{match.PostId}", match.Score))
            .ToList();
        return new ExternalDiscoveryResult(matches);
    }

    private async Task<ExternalDiscoveryResult> DiscoverByMd5Async(string? md5Hash, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(md5Hash))
        {
            return new ExternalDiscoveryResult([]);
        }

        using var response = await _httpClient.GetAsync($"/posts.json?tags=md5:{Uri.EscapeDataString(md5Hash)}&limit=1", cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw ExternalProviderException.ForHttpStatus(
                Provider,
                $"Danbooru md5 discovery failed with status code {(int)response.StatusCode}.",
                response.StatusCode);
        }

        var payload = await response.Content.ReadFromJsonAsync<List<DanbooruPostDto>>(cancellationToken: cancellationToken) ?? [];
        var post = payload.FirstOrDefault();
        if (post == null)
        {
            return new ExternalDiscoveryResult([]);
        }

        var canonicalUrl = $"https://danbooru.donmai.us/posts/{post.Id}";
        return new ExternalDiscoveryResult([new DiscoveredUrlMatch(canonicalUrl, 100m)]);
    }

    private static IReadOnlyList<ExternalTagData> ParseTags(string? rawTags, TagCategoryKind category)
        => string.IsNullOrWhiteSpace(rawTags)
            ? []
            : rawTags.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(tag => new ExternalTagData(tag, category))
                .ToList();

    [GeneratedRegex(@"https?://danbooru\.donmai\.us/posts/(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DanbooruUrlRegex();
}
