using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Jobs;

public class CleanupUnusedTagsJob(
    IServiceScopeFactory scopeFactory,
    ILogger<CleanupUnusedTagsJob> logger) : IScheduledJob
{
    public int DisplayOrder => 67;
    public JobKey Key => JobKey.Parse("cleanup-unused-tags");
    public string Name => "Cleanup Unused Tags";
    public string Description => "Removes tags without posts, except those with aliases or implications.";
    public bool SupportsAllMode => false;
    public string DefaultCron => "55 */6 * * *";

    public async Task<Result<string>> ExecuteAsync(JobContext context)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();

        context.Reporter.Report("Removing unused tags...");

        // Deleting a tag cascades to its aliases and implications, which the user set up by hand.
        var removed = await db.Tags
            .Where(tag => !tag.PostTags.Any()
                && !tag.Aliases.Any()
                && !db.TagImplications.Any(i => i.TagId == tag.Id || i.ImpliedTagId == tag.Id))
            .ExecuteDeleteAsync(context.CancellationToken);

        logger.LogInformation("Unused tag cleanup complete: {Removed} removed", removed);
        return $"Removed {removed} unused tags.";
    }
}
