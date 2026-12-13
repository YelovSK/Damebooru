namespace Damebooru.Core.External;

public sealed record SauceNaoMatch(
    decimal Similarity,
    IReadOnlyList<string> ExternalUrls,
    long? DanbooruPostId,
    long? GelbooruPostId,
    long? PixivPostId);
