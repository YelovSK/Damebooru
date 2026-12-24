using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services.AutoTagging;

internal static class AutoTagStatuses
{
    /// <summary>The auto-tagging status of every given post, including those never scanned.</summary>
    public static async Task<Dictionary<int, PostAutoTagStatusDto>> LoadAsync(
        DamebooruDbContext context,
        IReadOnlyCollection<int> postIds,
        CancellationToken cancellationToken)
    {
        var enabledProviders = await new AutoTagDiscoverySettingsService(context).GetEnabledDiscoveryProvidersAsync(cancellationToken);

        var scans = context.PostAutoTagScans.AsNoTracking().Where(s => postIds.Contains(s.PostId));
        var scansByPostId = await scans
            .AsSplitQuery()
            .Include(s => s.Steps)
            .Include(s => s.Candidates)
            .ToDictionaryAsync(s => s.PostId, cancellationToken);
        var tagCounts = await scans
            .SelectMany(s => s.Tags)
            .GroupBy(t => new { t.ScanId, t.Provider })
            .Select(g => new { g.Key.ScanId, g.Key.Provider, Count = g.Count() })
            .ToDictionaryAsync(g => (g.ScanId, g.Provider), g => g.Count, cancellationToken);
        var sourceCounts = await scans
            .SelectMany(s => s.Sources)
            .GroupBy(s => new { s.ScanId, s.Provider })
            .Select(g => new { g.Key.ScanId, g.Key.Provider, Count = g.Count() })
            .ToDictionaryAsync(g => (g.ScanId, g.Provider), g => g.Count, cancellationToken);

        return postIds.ToDictionary(id => id, id => CreateStatus(scansByPostId.GetValueOrDefault(id)));

        PostAutoTagStatusDto CreateStatus(PostAutoTagScan? scan)
            => new()
            {
                HasScan = scan != null,
                ScanStatus = scan?.Status,
                LastStartedAtUtc = scan?.LastStartedAtUtc,
                LastCompletedAtUtc = scan?.LastCompletedAtUtc,
                DiscoveryProviders = AutoTagDiscoveryPlan.OrderedDiscoveryProviders
                    .Select(provider => CreateProviderStatus(scan, provider, AutoTagScanStepKind.Discovery, enabledProviders.Contains(provider)))
                    .ToList(),
                MetadataProviders = AutoTagDiscoveryPlan.MetadataProviders
                    .Select(provider => CreateProviderStatus(scan, provider, AutoTagScanStepKind.Metadata, isEnabled: true))
                    .ToList(),
                Candidates = scan?.Candidates
                    .OrderByDescending(candidate => candidate.Similarity)
                    .Select(candidate => new PostAutoTagCandidateDto
                    {
                        DiscoveryProvider = candidate.DiscoveryProvider,
                        Provider = candidate.Provider,
                        ExternalPostId = candidate.ExternalPostId,
                        Similarity = candidate.Similarity,
                        CanonicalUrl = candidate.CanonicalUrl,
                    })
                    .ToList() ?? [],
            };

        PostAutoTagProviderStatusDto CreateProviderStatus(PostAutoTagScan? scan, AutoTagProvider provider, AutoTagScanStepKind kind, bool isEnabled)
        {
            var step = scan?.Steps.FirstOrDefault(s => s.Provider == provider && s.Kind == kind);
            return new PostAutoTagProviderStatusDto
            {
                Provider = provider,
                Kind = kind,
                Status = step?.Status,
                IsEnabled = isEnabled,
                AttemptCount = step?.AttemptCount ?? 0,
                LastAttemptAtUtc = step?.LastAttemptAtUtc,
                NextRetryAtUtc = step?.NextRetryAtUtc,
                LastError = step?.LastError,
                ExternalPostId = step?.ExternalPostId,
                TagCount = scan == null ? 0 : tagCounts.GetValueOrDefault((scan.Id, provider)),
                SourceCount = scan == null ? 0 : sourceCounts.GetValueOrDefault((scan.Id, provider)),
            };
        }
    }
}
