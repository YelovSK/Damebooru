using Damebooru.Core.Entities;

namespace Damebooru.Core.External;

public sealed record ExternalPostReference(AutoTagProvider Provider, long ExternalPostId, decimal Score);
