using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Damebooru.Core.Config;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Processing.Infrastructure.External.Shared;
using Damebooru.Processing.Services;

namespace Damebooru.Processing.Infrastructure.External.AiTagging;

internal sealed class AiTaggingClient(HttpClient httpClient, DamebooruConfig config) : IAiTaggingClient
{
    private static readonly ISet<string> SupportedUploadContentTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/jpg",
        "image/png",
        "image/webp",
        "image/bmp",
        "image/gif",
    };

    private static readonly ISet<string> SupportedUploadExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".webp",
        ".bmp",
        ".gif",
    };

    private static readonly ImageUploadPreparationOptions UploadPreparationOptions = new()
    {
        SupportedUploadContentTypes = SupportedUploadContentTypes,
        SupportedUploadExtensions = SupportedUploadExtensions,
    };

    private readonly HttpClient _httpClient = httpClient;
    private readonly AiTaggingConfig _config = config.AiTagging;

    public async Task<Result<AiTaggingResult>> TagAsync(
        Stream fileStream,
        string fileName,
        string? contentType,
        decimal threshold,
        decimal? minConfidence = null,
        int? topK = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileStream);

        PreparedUploadStream preparedUpload;
        try
        {
            preparedUpload = await ImageUploadPreparer.PrepareAsync(fileStream, fileName, contentType, UploadPreparationOptions, cancellationToken);
        }
        catch (ImageUploadPreparationException ex)
        {
            return Error.InvalidInput($"AI tagging upload preparation failed: {ex.Message}");
        }

        await using var upload = preparedUpload;
        using var formData = new MultipartFormDataContent();
        var fileContent = new StreamContent(upload.Stream);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(upload.ContentType);
        formData.Add(fileContent, "file", upload.FileName);
        formData.Add(new StringContent(ToInvariantString(threshold)), "threshold");
        formData.Add(new StringContent(ToInvariantString(minConfidence ?? _config.MinConfidence)), "min_confidence");
        formData.Add(new StringContent((topK ?? _config.TopK).ToString(CultureInfo.InvariantCulture)), "top_k");

        AiTaggingResponseDto? payload;
        try
        {
            using var response = await _httpClient.PostAsync("/tag", formData, cancellationToken);
            if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                return Error.ServiceUnavailable("AI tagging service is not ready.");
            }

            if (!response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync(cancellationToken);
                return Error.ServiceUnavailable($"AI tagging request failed with HTTP {(int)response.StatusCode}: {content}");
            }

            payload = await response.Content.ReadFromJsonAsync<AiTaggingResponseDto>(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            return Error.ServiceUnavailable($"AI tagging service is unavailable: {ex.Message}");
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            return Error.ServiceUnavailable($"AI tagging service timed out: {ex.Message}");
        }
        catch (JsonException ex)
        {
            return Error.ServiceUnavailable($"Could not deserialize AI tagging response: {ex.Message}");
        }

        if (payload is null)
        {
            return Error.ServiceUnavailable("Could not deserialize AI tagging response.");
        }

        return new AiTaggingResult(
            payload.Model,
            payload.Provider,
            payload.Threshold,
            payload.MinConfidence,
            payload.ElapsedMilliseconds,
            payload.Tags
                .Select(tag => (Tag: tag, Category: MapCategory(tag.Category)))
                .Where(tag => tag.Category != null)
                .Select(tag => new AiTagData(tag.Tag.Name, tag.Tag.Score, tag.Category!.Value, tag.Tag.Category))
                .ToList(),
            PostRatings.Parse(payload.Rating));
    }

    private static string ToInvariantString(decimal value)
        => value.ToString(CultureInfo.InvariantCulture);

    private static TagCategoryKind? MapCategory(string category)
        => category.ToLowerInvariant() switch
        {
            "general" => TagCategoryKind.General,
            "artist" or "style" => TagCategoryKind.Artist,
            "copyright" => TagCategoryKind.Copyright,
            "character" => TagCategoryKind.Character,
            "meta" => TagCategoryKind.Meta,
            _ => null,
        };

    private sealed class AiTaggingResponseDto
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("provider")]
        public string Provider { get; set; } = string.Empty;

        [JsonPropertyName("threshold")]
        public decimal Threshold { get; set; }

        [JsonPropertyName("min_confidence")]
        public decimal MinConfidence { get; set; }

        [JsonPropertyName("elapsed_ms")]
        public decimal ElapsedMilliseconds { get; set; }

        [JsonPropertyName("rating")]
        public string? Rating { get; set; }

        [JsonPropertyName("tags")]
        public List<AiTagDto> Tags { get; set; } = [];
    }

    private sealed class AiTagDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("score")]
        public decimal Score { get; set; }

        [JsonPropertyName("category")]
        public string Category { get; set; } = "general";
    }
}
