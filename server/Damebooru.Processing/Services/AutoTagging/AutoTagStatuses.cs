using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services.AutoTagging;

internal static class AutoTagStatuses
{
    /// <summary>The auto-tagging status of every given post, including those never searched for.</summary>
    public static async Task<Dictionary<int, PostAutoTagStatusDto>> LoadAsync(
        DamebooruDbContext context,
        IReadOnlyCollection<int> postIds,
        CancellationToken cancellationToken)
    {
        var enabledProviders = await new AutoTagDiscoverySettingsService(context).GetEnabledDiscoveryProvidersAsync(cancellationToken);
        var searches = (await context.PostBooruSearches
                .AsNoTracking()
                .Where(s => postIds.Contains(s.PostId) && s.ContentHash == s.Post.ContentHash)
                .ToListAsync(cancellationToken))
            .ToDictionary(s => (s.PostId, s.Provider));
        var matches = (await context.PostBooruMatches
                .AsNoTracking()
                .Where(m => postIds.Contains(m.PostId) && m.Status != BooruMatchStatus.Rejected)
                .OrderBy(m => m.Booru)
                .ToListAsync(cancellationToken))
            .ToLookup(m => m.PostId);

        return postIds.ToDictionary(id => id, id => new PostAutoTagStatusDto
        {
            Searches = BooruTagPlan.SearchOrder
                .Select(provider =>
                {
                    var search = searches.GetValueOrDefault((id, provider));
                    return new PostBooruSearchDto
                    {
                        Provider = provider,
                        IsEnabled = enabledProviders.Contains(provider),
                        Outcome = search?.Outcome,
                        SearchedAtUtc = search?.SearchedAtUtc,
                        Error = search?.Error,
                    };
                })
                .ToList(),
            Matches = matches[id]
                .Select(match => new PostBooruMatchDto
                {
                    Booru = match.Booru,
                    ExternalPostId = match.ExternalPostId,
                    Url = BooruPostUrl.For(match.Booru, match.ExternalPostId),
                    FoundBy = match.FoundBy,
                    Similarity = match.Similarity,
                    Status = match.Status,
                    CheckedAtUtc = match.CheckedAtUtc,
                    Error = match.Error,
                })
                .ToList(),
        });
    }
}
