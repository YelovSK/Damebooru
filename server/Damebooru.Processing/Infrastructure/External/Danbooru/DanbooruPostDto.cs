using System.Text.Json.Serialization;

namespace Damebooru.Processing.Infrastructure.External.Danbooru;

internal sealed class DanbooruPostDto
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("md5")]
    public string? Md5 { get; set; }

    [JsonPropertyName("image_width")]
    public int? ImageWidth { get; set; }

    [JsonPropertyName("image_height")]
    public int? ImageHeight { get; set; }

    [JsonPropertyName("file_size")]
    public long? FileSize { get; set; }

    /// <summary>Missing for posts the account can't see the file of.</summary>
    [JsonPropertyName("file_url")]
    public string? FileUrl { get; set; }

    [JsonPropertyName("rating")]
    public string? Rating { get; set; }

    [JsonPropertyName("source")]
    public string? Source { get; set; }

    [JsonPropertyName("tag_string_general")]
    public string? TagStringGeneral { get; set; }

    [JsonPropertyName("tag_string_artist")]
    public string? TagStringArtist { get; set; }

    [JsonPropertyName("tag_string_character")]
    public string? TagStringCharacter { get; set; }

    [JsonPropertyName("tag_string_copyright")]
    public string? TagStringCopyright { get; set; }

    [JsonPropertyName("tag_string_meta")]
    public string? TagStringMeta { get; set; }
}
