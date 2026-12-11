using Damebooru.Core.External;
using Damebooru.Core.Results;

namespace Damebooru.Core.Interfaces;

public interface IAiTaggingClient
{
    Task<Result<AiTaggingResult>> TagAsync(
        Stream fileStream,
        string fileName,
        string? contentType,
        decimal threshold,
        decimal? minConfidence = null,
        int? topK = null,
        CancellationToken cancellationToken = default);
}
