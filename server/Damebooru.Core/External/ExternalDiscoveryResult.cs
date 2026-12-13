namespace Damebooru.Core.External;

public sealed record ExternalDiscoveryResult(IReadOnlyList<DiscoveredUrlMatch> Matches);
