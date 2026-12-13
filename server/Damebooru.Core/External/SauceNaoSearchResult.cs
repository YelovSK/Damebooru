namespace Damebooru.Core.External;

public sealed record SauceNaoSearchResult(
    int Status,
    IReadOnlyList<SauceNaoMatch> Matches);
