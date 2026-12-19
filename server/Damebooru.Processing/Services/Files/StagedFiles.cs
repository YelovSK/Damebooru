using Damebooru.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Services.Files;

/// <summary>
/// Helpers for writing library files the way the watcher expects: staged under a temporary name it ignores, then renamed into place.
/// </summary>
internal static class StagedFiles
{
    public static string NewPath(string directory, string purpose)
        => Path.Combine(directory, $".damebooru-{purpose}-{Guid.NewGuid():N}.tmp");

    public static async Task<bool> IsTakenAsync(
        DamebooruDbContext dbContext,
        int libraryId,
        string relativePath,
        string fullPath,
        CancellationToken cancellationToken)
        => File.Exists(fullPath)
            || await dbContext.PostFiles.AnyAsync(pf => pf.LibraryId == libraryId && pf.RelativePath == relativePath, cancellationToken);

    public static void DeleteQuietly(ILogger logger, IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to clean up {Path}", path);
            }
        }
    }
}
