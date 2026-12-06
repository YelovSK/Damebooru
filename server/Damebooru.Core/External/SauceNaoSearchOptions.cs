namespace Damebooru.Core.External;

public sealed record SauceNaoSearchOptions(
    bool PrivacyMode = false,
    decimal? MinimumSimilarity = null);
