using Damebooru.Core.Entities;
using Damebooru.Core.External;

namespace Damebooru.Processing.Infrastructure.External.Shared;

internal static class ExternalFileDownloader
{
    public static async Task<HttpResponseMessage> GetAsync(
        HttpClient httpClient,
        AutoTagProvider provider,
        string url,
        CancellationToken cancellationToken)
    {
        var response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            response.Dispose();
            throw ExternalProviderException.ForHttpStatus(
                provider,
                $"{provider} file download failed with status code {(int)response.StatusCode}.",
                response.StatusCode);
        }

        return response;
    }
}
