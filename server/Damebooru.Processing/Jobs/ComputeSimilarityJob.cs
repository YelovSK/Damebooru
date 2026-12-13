using Damebooru.Core.Config;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Damebooru.Processing.Jobs;

public class ComputeSimilarityJob(
    IServiceScopeFactory scopeFactory,
    MediaEnrichmentService enrichment,
    ILogger<ComputeSimilarityJob> logger,
    IOptions<DamebooruConfig> config) : IJob
{
    public static readonly JobKey JobKey = JobKeys.ComputeSimilarity;
    public const string JobName = "Compute Similarity";

    public int DisplayOrder => 30;
    public JobKey Key => JobKey;
    public string Name => JobName;
    public string Description => "Computes 256-bit PDQ hashes for image posts.";
    public bool SupportsAllMode => true;

    public async Task<string> ExecuteAsync(JobContext context)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();

        var query = db.Posts.AsNoTracking().Where(p => p.ContentType.StartsWith("image/"));
        if (context.Mode == JobMode.Missing)
        {
            query = query.Where(p => string.IsNullOrEmpty(p.PdqHash256));
        }

        var (total, processed, failed) = await PostEnrichmentBatches.RunAsync(
            db, query, context, logger, "Computing similarity hashes...", config.Value.Processing.SimilarityParallelism,
            enrichment.ComputeSimilarityAsync,
            (post, result) => post.PdqHash256 = result!.PdqHash256);

        return total == 0
            ? "All similarity hashes are up to date."
            : $"Computed {processed} similarity hashes ({failed} failed).";
    }
}
