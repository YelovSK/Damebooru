using System.Text.Json.Serialization;

namespace Damebooru.Processing.Infrastructure.External.Danbooru;

internal sealed class DanbooruIqdbMatchDto
{
    [JsonPropertyName("post_id")]
    public long PostId { get; set; }

    [JsonPropertyName("score")]
    public decimal Score { get; set; }
}
