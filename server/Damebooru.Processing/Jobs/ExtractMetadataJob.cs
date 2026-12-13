using Damebooru.Core.Config;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Damebooru.Processing.Jobs;

public class ExtractMetadataJob(
    IServiceScopeFactory scopeFactory,
    MediaEnrichmentService enrichment,
    ILogger<ExtractMetadataJob> logger,
    IOptions<DamebooruConfig> config) : IJob
{
    public static readonly JobKey JobKey = JobKeys.ExtractMetadata;
    public const string JobName = "Extract Metadata";

    public int DisplayOrder => 20;
    public JobKey Key => JobKey;
    public string Name => JobName;
    public string Description => "Extracts dimensions and content type for posts.";
    public bool SupportsAllMode => true;

    public async Task<string> ExecuteAsync(JobContext context)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();

        var query = db.Posts.AsNoTracking();
        if (context.Mode == JobMode.Missing)
        {
            query = query.Where(p => p.Width == null);
        }

        var (total, processed, failed) = await PostEnrichmentBatches.RunAsync(
            db, query, context, logger, "Extracting metadata...", config.Value.Processing.MetadataParallelism,
            enrichment.ExtractMetadataAsync,
            (post, metadata) =>
            {
                post.Width = metadata.Width;
                post.Height = metadata.Height;
            });

        return total == 0
            ? "All metadata is up to date."
            : $"Extracted metadata for {processed} posts ({failed} failed).";
    }
}
