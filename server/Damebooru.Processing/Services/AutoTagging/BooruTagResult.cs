using Damebooru.Core.External;

namespace Damebooru.Processing.Services.AutoTagging;

public sealed class BooruTagResult
{
    public int AddedTags { get; internal set; }
    public int RemovedTags { get; internal set; }
    public int UpdatedTagCategories { get; internal set; }
    public int AddedSources { get; internal set; }
    public bool HasMatch { get; internal set; }

    /// <summary>Whether there was more to do, but the provider needed for it was unavailable.</summary>
    public bool IsPostponed { get; internal set; }

    /// <summary>Why a request failed, if one did. Whatever failed is retried later.</summary>
    public Exception? Failure { get; internal set; }

    public ExternalProviderException? ProviderFailure => Failure as ExternalProviderException;
}
