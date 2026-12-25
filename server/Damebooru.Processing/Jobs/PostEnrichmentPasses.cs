using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;

namespace Damebooru.Processing.Jobs;

/// <summary>
/// Fills in whatever metadata, similarity hashes and thumbnails posts are missing, one pass per kind,
/// so a fresh library becomes browsable before its slow passes finish.
/// </summary>
public sealed class PostEnrichmentPasses(
    ExtractMetadataJob metadata,
    ComputeSimilarityJob similarity,
    GenerateThumbnailsJob thumbnails)
{
    public async Task<Result<string>> RunMissingAsync(JobContext context)
    {
        var passContext = context with { Mode = JobMode.Missing };

        IJob[] passes = [metadata, similarity, thumbnails];
        var summaries = new List<string>();
        foreach (var pass in passes)
        {
            var result = await pass.ExecuteAsync(passContext);
            if (!result.IsSuccess(out var summary, out var error))
            {
                return error;
            }

            summaries.Add(summary);
        }

        return string.Join(" ", summaries);
    }
}
