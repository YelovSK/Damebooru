namespace Damebooru.Core.Entities;

public enum BooruSearchOutcome
{
    NoMatch = 0,
    Matched = 1,

    /// <summary>The provider refuses this image, so asking again can't help until the content changes.</summary>
    ImageRejected = 2,
    Failed = 3,
}
