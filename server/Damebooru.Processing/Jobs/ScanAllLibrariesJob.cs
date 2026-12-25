using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Damebooru.Processing.Jobs;

public class ScanAllLibrariesJob : IScheduledJob
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PostEnrichmentPasses _enrichmentPasses;

    public ScanAllLibrariesJob(IServiceScopeFactory scopeFactory, PostEnrichmentPasses enrichmentPasses)
    {
        _scopeFactory = scopeFactory;
        _enrichmentPasses = enrichmentPasses;
    }

    public int DisplayOrder => 10;
    public JobKey Key => JobKeys.ScanAllLibraries;
    public string Name => "Scan All Libraries";
    public string Description => "Scans all libraries, then extracts metadata, similarity hashes and thumbnails for posts missing them.";
    public bool SupportsAllMode => false;
    public string DefaultCron => "0 */6 * * *";

    public async Task<Result<string>> ExecuteAsync(JobContext context)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
        var syncService = scope.ServiceProvider.GetRequiredService<ILibrarySyncProcessor>();

        var libraries = await dbContext.Libraries.ToListAsync(context.CancellationToken);
        if (libraries.Count == 0)
        {
            return "No libraries configured.";
        }

        var result = ScanResult.Empty;
        var failures = new List<string>();
        foreach (var library in libraries)
        {
            var scan = await syncService.ProcessDirectoryAsync(library, library.Path, context.Reporter, context.CancellationToken);
            if (scan.IsSuccess(out var libraryResult, out var error))
            {
                result += libraryResult;
            }
            else
            {
                failures.Add(error.Message);
            }
        }

        var summary = result.Summary;
        if ((await _enrichmentPasses.RunMissingAsync(context)).IsSuccess(out var enrichmentSummary, out var enrichmentError))
        {
            summary += $" {enrichmentSummary}";
        }
        else
        {
            failures.Add(enrichmentError.Message);
        }

        return failures.Count == 0
            ? summary
            : Error.ServiceUnavailable($"{string.Join(" ", failures)} {summary}");
    }
}
