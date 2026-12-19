using Damebooru.Core.Entities;
using Damebooru.Core.External;

namespace Damebooru.Processing.Infrastructure.External.Shared;

internal static class ExternalFileDownloader
{
    public static async Task<HttpResponseMessage> GetAsync(
        HttpClient httpClient,
        AutoTagProvider provider,
        string url,
        CancellationToken cancellationToken,
        Uri? referrer = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Referrer = referrer;
        var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            response.Dispose();
            throw ExternalProviderException.ForHttpStatus(
                provider,
                $"{provider} file download failed with status code {(int)response.StatusCode}.",
                response.StatusCode);
        }

        // A blocked download can still end in a 200, on an HTML page the booru redirected to.
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType == null || !(mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || mediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase)))
        {
            response.Dispose();
            throw new ExternalProviderException(provider, $"{provider} sent {mediaType ?? "an untyped response"} instead of the file.");
        }

        return response;
    }
}
