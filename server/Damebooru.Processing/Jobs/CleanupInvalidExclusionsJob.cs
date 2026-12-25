using Damebooru.Core.Interfaces;
using Damebooru.Core.Paths;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Jobs;

public class CleanupInvalidExclusionsJob : IScheduledJob
{
    public static readonly JobKey JobKey = JobKeys.CleanupInvalidExclusions;
    public const string JobName = "Cleanup Invalid Exclusions";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<CleanupInvalidExclusionsJob> _logger;
    private readonly IHasherService _hasher;
    private readonly string _contentRootPath;

    private sealed record ExclusionCandidate(int Id, string LibraryPath, string RelativePath, string ContentHash);

    public CleanupInvalidExclusionsJob(
        IServiceScopeFactory scopeFactory,
        ILogger<CleanupInvalidExclusionsJob> logger,
        IHasherService hasher,
        IHostEnvironment hostEnvironment)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _hasher = hasher;
        _contentRootPath = hostEnvironment.ContentRootPath;
    }

    public int DisplayOrder => 65;
    public JobKey Key => JobKey;
    public string Name => JobName;
    public string Description => "Removes exclusions for missing files or hash mismatches.";
    public bool SupportsAllMode => false;
    public string DefaultCron => "50 */6 * * *";

    public async Task<string> ExecuteAsync(JobContext context)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();

        var candidates = await db.ExcludedFiles
            .AsNoTracking()
            .Select(e => new ExclusionCandidate(
                e.Id,
                e.Library.Path,
                e.RelativePath,
                e.ContentHash))
            .ToListAsync(context.CancellationToken);

        if (candidates.Count == 0)
        {
            return "No exclusions found.";
        }

        // Files on an unmounted drive look deleted, and the drive often leaves an empty folder behind.
        var unavailableLibraryPaths = candidates
            .Select(e => e.LibraryPath)
            .Distinct()
            .Where(path => !HasContent(ResolveLibraryPath(path)))
            .ToHashSet();
        foreach (var path in unavailableLibraryPaths)
        {
            _logger.LogWarning("Keeping exclusions of library path {Path}: the folder is missing or empty", path);
        }

        var skipped = candidates.RemoveAll(e => unavailableLibraryPaths.Contains(e.LibraryPath));

        var idsToRemove = new List<int>(capacity: Math.Min(candidates.Count, 1024));
        var removedMissing = 0;
        var removedHashMismatch = 0;
        var failed = 0;

        for (var index = 0; index < candidates.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            var entry = candidates[index];
            try
            {
                if (!TryResolveSafeFullPath(entry.LibraryPath, entry.RelativePath, out var fullPath))
                {
                    idsToRemove.Add(entry.Id);
                    removedMissing++;
                }
                else if (!File.Exists(fullPath))
                {
                    idsToRemove.Add(entry.Id);
                    removedMissing++;
                }
                else
                {
                    var currentHash = await _hasher.ComputeContentHashAsync(fullPath, context.CancellationToken);
                    if (string.IsNullOrWhiteSpace(currentHash)
                        || !string.Equals(currentHash, entry.ContentHash, StringComparison.OrdinalIgnoreCase))
                    {
                        idsToRemove.Add(entry.Id);
                        removedHashMismatch++;
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogWarning(ex, "Failed to validate exclusion {Id} ({Path})", entry.Id, entry.RelativePath);
            }

            context.Reporter.Report("Validating exclusions...", index + 1, candidates.Count);
        }

        if (idsToRemove.Count > 0)
        {
            const int batchSize = 500;
            for (var i = 0; i < idsToRemove.Count; i += batchSize)
            {
                var batch = idsToRemove.Skip(i).Take(batchSize).ToList();
                await db.ExcludedFiles
                    .Where(e => batch.Contains(e.Id))
                    .ExecuteDeleteAsync(context.CancellationToken);
            }
        }

        var removedTotal = removedMissing + removedHashMismatch;

        _logger.LogInformation(
            "Invalid exclusion cleanup complete: {Scanned} scanned, {RemovedTotal} removed ({RemovedMissing} missing, {RemovedHashMismatch} hash mismatch), {Failed} failed, {Skipped} skipped",
            candidates.Count,
            removedTotal,
            removedMissing,
            removedHashMismatch,
            failed,
            skipped);
        var summary = $"Removed {removedTotal} invalid exclusions ({failed} failed validations).";
        return skipped == 0 ? summary : $"{summary} Skipped {skipped} in unavailable libraries.";
    }

    private string ResolveLibraryPath(string libraryPath)
        => Path.IsPathRooted(libraryPath) ? libraryPath : Path.Combine(_contentRootPath, libraryPath);

    private static bool HasContent(string directoryPath)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(directoryPath).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool TryResolveSafeFullPath(string libraryPath, string relativePath, out string fullPath)
    {
        fullPath = string.Empty;

        if (!SafeSubpathResolver.TryResolve(ResolveLibraryPath(libraryPath), relativePath, out var candidatePath))
        {
            return false;
        }

        fullPath = candidatePath;
        return true;
    }
}
