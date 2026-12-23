using Damebooru.Core.Entities;

namespace Damebooru.Processing.Services.AutoTagging;

internal static class AutoTagDiscoveryPlan
{
    public static readonly AutoTagProvider[] OrderedDiscoveryProviders =
    [
        AutoTagProvider.SauceNao,
        AutoTagProvider.Iqdb,
        AutoTagProvider.Danbooru,
        AutoTagProvider.Gelbooru,
    ];

    public static readonly AutoTagProvider[] MetadataProviders =
    [
        AutoTagProvider.Danbooru,
        AutoTagProvider.Gelbooru,
    ];

    /// <summary>
    /// Boorus find a video by its exact file, while a reverse image search only sees one frame, so the boorus go first.
    /// </summary>
    public static AutoTagProvider[] OrderForVideo(IEnumerable<AutoTagProvider> providers)
        => providers.OrderBy(IsReverseImageSearch).ToArray();

    public static bool IsReverseImageSearch(AutoTagProvider provider)
        => provider is AutoTagProvider.SauceNao or AutoTagProvider.Iqdb;
}
