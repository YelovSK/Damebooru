using Damebooru.Core.Entities;
using Damebooru.Core.Results;

namespace Damebooru.Core.Interfaces;

public interface ILibrarySyncProcessor
{
    /// <summary>
    /// Processes a created or changed file.
    /// </summary>
    Task ProcessChangedFileAsync(Library library, MediaSourceItem item, CancellationToken cancellationToken);

    /// <summary>
    /// Processes a deleted file by its prior relative path.
    /// </summary>
    Task ProcessDeletedFileAsync(Library library, string relativePath, CancellationToken cancellationToken);

    /// <summary>
    /// Processes a deleted directory by its prior relative path prefix.
    /// </summary>
    Task ProcessDeletedDirectoryAsync(Library library, string relativePathPrefix, CancellationToken cancellationToken);

    /// <summary>
    /// Processes a moved or renamed file.
    /// </summary>
    Task ProcessMovedFileAsync(Library library, string oldRelativePath, MediaSourceItem item, CancellationToken cancellationToken);

    /// <summary>
    /// Processes a moved or renamed directory within a library.
    /// </summary>
    Task ProcessMovedDirectoryAsync(Library library, string oldRelativePathPrefix, string newRelativePathPrefix, CancellationToken cancellationToken);

    /// <summary>
    /// Processes all files in a directory. Fails without changing anything when the directory looks unavailable.
    /// </summary>
    Task<Result<ScanResult>> ProcessDirectoryAsync(Library library, string directoryPath, IJobReporter? reporter = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reconciles folder tags of every post with a file in the library, without touching the file system.
    /// </summary>
    Task ReconcileLibraryFolderTagsAsync(int libraryId, CancellationToken cancellationToken);
}
