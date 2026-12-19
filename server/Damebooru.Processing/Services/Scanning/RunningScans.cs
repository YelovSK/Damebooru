using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services.Scanning;

internal static class RunningScans
{
    /// <summary>
    /// A running scan works from a snapshot of post files taken when it started, so it would undo files the server moves meanwhile.
    /// </summary>
    /// <returns>The error to refuse with while a scan runs, otherwise null.</returns>
    public static async Task<Error?> CheckIdleAsync(DamebooruDbContext dbContext, IJobService jobService, CancellationToken cancellationToken)
    {
        var libraryIds = await dbContext.Libraries.Select(l => l.Id).ToListAsync(cancellationToken);
        return jobService.IsRunning(JobKeys.ScanAllLibraries) || libraryIds.Any(id => jobService.IsRunning(JobKeys.ScanLibrary(id)))
            ? Error.Conflict("A library scan is running. Try again when it finishes.")
            : null;
    }
}
