using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Paths;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Services.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Damebooru.Processing.Services;

public class LibraryService
{
    private const int BatchSize = 500;

    private readonly DamebooruDbContext _context;
    private readonly IJobService _jobService;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly FolderTaggingService _folderTaggingService;

    public LibraryService(
        DamebooruDbContext context,
        IJobService jobService,
        IServiceScopeFactory scopeFactory,
        FolderTaggingService folderTaggingService)
    {
        _context = context;
        _jobService = jobService;
        _scopeFactory = scopeFactory;
        _folderTaggingService = folderTaggingService;
    }

    public async Task<List<LibraryDto>> GetLibrariesAsync(CancellationToken cancellationToken = default)
    {
        var libraries = await _context.Libraries
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var stats = await _context.PostFiles
            .AsNoTracking()
            .GroupBy(pf => pf.LibraryId)
            .Select(g => new
            {
                LibraryId = g.Key,
                PostCount = g.Select(pf => pf.PostId).Distinct().Count(),
                TotalSizeBytes = g.Sum(pf => pf.Post.SizeBytes),
                LastImportDate = g.Max(pf => (DateTime?)pf.Post.ImportDate)
            })
            .ToDictionaryAsync(x => x.LibraryId, cancellationToken);

        var ignoredPathsByLibrary = await LoadPathPrefixesAsync(_context.LibraryIgnoredPaths, cancellationToken);
        var autoTagExcludedPathsByLibrary = await LoadPathPrefixesAsync(_context.LibraryAutoTagExcludedPaths, cancellationToken);

        return libraries.Select(l =>
        {
            stats.TryGetValue(l.Id, out var s);
            ignoredPathsByLibrary.TryGetValue(l.Id, out var ignoredPaths);
            autoTagExcludedPathsByLibrary.TryGetValue(l.Id, out var autoTagExcludedPaths);
            return new LibraryDto
            {
                Id = l.Id,
                Name = l.Name,
                Path = l.Path,
                Kind = l.Kind,
                ScanIntervalHours = l.ScanInterval.TotalHours,
                PostCount = s?.PostCount ?? 0,
                TotalSizeBytes = s?.TotalSizeBytes ?? 0,
                LastImportDate = s?.LastImportDate,
                IgnoredPaths = ignoredPaths ?? [],
                AutoTagExcludedPaths = autoTagExcludedPaths ?? []
            };
        }).ToList();
    }

    public async Task<Result<LibraryDto>> GetLibraryAsync(int id, CancellationToken cancellationToken = default)
    {
        var library = await _context.Libraries.FindAsync(new object[] { id }, cancellationToken);
        if (library == null)
        {
            return Result<LibraryDto>.Failure(OperationError.NotFound, "Library not found.");
        }

        return Result<LibraryDto>.Success(await BuildLibraryDtoAsync(library, cancellationToken));
    }

    public async Task<Result<LibraryDto>> CreateLibraryAsync(CreateLibraryDto dto)
    {
        if (!Directory.Exists(dto.Path))
        {
            return Result<LibraryDto>.Failure(OperationError.InvalidInput, $"Directory specified does not exist: {dto.Path}");
        }

        var library = new Library
        {
            Name = string.IsNullOrWhiteSpace(dto.Name)
                ? Path.GetFileName(Path.TrimEndingDirectorySeparator(dto.Path))
                : dto.Name.Trim(),
            Path = dto.Path,
            Kind = dto.Kind,
            ScanInterval = TimeSpan.FromHours(1)
        };

        _context.Libraries.Add(library);
        await _context.SaveChangesAsync();

        return Result<LibraryDto>.Success(new LibraryDto
        {
            Id = library.Id,
            Name = library.Name,
            Path = library.Path,
            Kind = library.Kind,
            ScanIntervalHours = library.ScanInterval.TotalHours,
            PostCount = 0,
            TotalSizeBytes = 0,
            LastImportDate = null,
            IgnoredPaths = [],
            AutoTagExcludedPaths = []
        });
    }

    public async Task<Result<AddLibraryIgnoredPathResultDto>> AddIgnoredPathAsync(int libraryId, AddLibraryPathPrefixDto dto)
    {
        var added = await AddPathPrefixAsync(_context.LibraryIgnoredPaths, libraryId, dto.Path);
        if (!added.IsSuccess)
        {
            return Result<AddLibraryIgnoredPathResultDto>.Failure(added.Error!.Value, added.Message!);
        }

        return Result<AddLibraryIgnoredPathResultDto>.Success(new AddLibraryIgnoredPathResultDto
        {
            IgnoredPath = added.Value!,
            RemovedPostCount = await DeletePostsInIgnoredPathAsync(libraryId, added.Value!.Path),
        });
    }

    public async Task<Result<AddLibraryAutoTagExcludedPathResultDto>> AddAutoTagExcludedPathAsync(int libraryId, AddLibraryPathPrefixDto dto)
    {
        var added = await AddPathPrefixAsync(_context.LibraryAutoTagExcludedPaths, libraryId, dto.Path);
        return added.IsSuccess
            ? Result<AddLibraryAutoTagExcludedPathResultDto>.Success(new AddLibraryAutoTagExcludedPathResultDto { ExcludedPath = added.Value! })
            : Result<AddLibraryAutoTagExcludedPathResultDto>.Failure(added.Error!.Value, added.Message!);
    }

    public Task<Result> DeleteIgnoredPathAsync(int libraryId, int ignoredPathId)
        => DeletePathPrefixAsync(_context.LibraryIgnoredPaths, libraryId, ignoredPathId, "Ignored path not found.");

    public Task<Result> DeleteAutoTagExcludedPathAsync(int libraryId, int excludedPathId)
        => DeletePathPrefixAsync(_context.LibraryAutoTagExcludedPaths, libraryId, excludedPathId, "Auto-tag excluded path not found.");

    private static async Task<Dictionary<int, List<LibraryPathPrefixDto>>> LoadPathPrefixesAsync<T>(
        IQueryable<T> prefixes,
        CancellationToken cancellationToken)
        where T : class, ILibraryPathPrefix
    {
        var rows = await prefixes
            .AsNoTracking()
            .Select(p => new { p.LibraryId, p.Id, p.RelativePathPrefix, p.CreatedDate })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(p => p.LibraryId)
            .ToDictionary(
                g => g.Key,
                g => g
                    .OrderBy(p => p.RelativePathPrefix)
                    .Select(p => new LibraryPathPrefixDto { Id = p.Id, Path = p.RelativePathPrefix, CreatedDate = p.CreatedDate })
                    .ToList());
    }

    /// <summary>Adds the prefix unless the library already has it, in any letter case.</summary>
    private async Task<Result<LibraryPathPrefixDto>> AddPathPrefixAsync<T>(DbSet<T> prefixes, int libraryId, string path)
        where T : class, ILibraryPathPrefix, new()
    {
        if (!await _context.Libraries.AnyAsync(l => l.Id == libraryId))
        {
            return Result<LibraryPathPrefixDto>.Failure(OperationError.NotFound, "Library not found.");
        }

        var normalizedPath = RelativePathMatcher.NormalizePath(path);
        if (string.IsNullOrEmpty(normalizedPath))
        {
            return Result<LibraryPathPrefixDto>.Failure(OperationError.InvalidInput, "Path cannot be empty.");
        }

        var prefix = (await prefixes.Where(p => p.LibraryId == libraryId).ToListAsync())
            .FirstOrDefault(p => string.Equals(p.RelativePathPrefix, normalizedPath, StringComparison.OrdinalIgnoreCase));
        if (prefix == null)
        {
            prefix = new T { LibraryId = libraryId, RelativePathPrefix = normalizedPath, CreatedDate = DateTime.UtcNow };
            prefixes.Add(prefix);
            await _context.SaveChangesAsync();
        }

        return Result<LibraryPathPrefixDto>.Success(new LibraryPathPrefixDto
        {
            Id = prefix.Id,
            Path = prefix.RelativePathPrefix,
            CreatedDate = prefix.CreatedDate,
        });
    }

    private static async Task<Result> DeletePathPrefixAsync<T>(IQueryable<T> prefixes, int libraryId, int id, string notFoundMessage)
        where T : class, ILibraryPathPrefix
    {
        var deleted = await prefixes
            .Where(p => p.Id == id && p.LibraryId == libraryId)
            .ExecuteDeleteAsync();
        return deleted == 0 ? Result.Failure(OperationError.NotFound, notFoundMessage) : Result.Success();
    }

    public async Task<Result<string>> ScanLibraryAsync(int libraryId)
    {
        var libraryExists = await _context.Libraries.AnyAsync(l => l.Id == libraryId);
        if (!libraryExists)
        {
            return Result<string>.Failure(OperationError.NotFound, "Library not found.");
        }

        var jobKey = JobKeys.ScanLibrary(libraryId);
        var jobId = await _jobService.StartJobAsync(
            jobKey,
            async ctx =>
            {
                using var scope = _scopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();
                var syncService = scope.ServiceProvider.GetRequiredService<ILibrarySyncProcessor>();

                var library = await dbContext.Libraries.FindAsync([libraryId], ctx.CancellationToken);
                if (library == null)
                {
                    return "Library no longer exists.";
                }

                var result = await syncService.ProcessDirectoryAsync(library, library.Path, ctx.Reporter, ctx.CancellationToken);
                var enrichmentPasses = scope.ServiceProvider.GetRequiredService<Jobs.PostEnrichmentPasses>();
                return $"{result.Summary} {await enrichmentPasses.RunMissingAsync(ctx)}";
            });

        return Result<string>.Success(jobId);
    }

    public async Task<Result> DeleteLibraryAsync(int id)
    {
        var library = await _context.Libraries.FindAsync(new object[] { id });
        if (library == null)
        {
            return Result.Failure(OperationError.NotFound, "Library not found.");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();

        var sharedPostIds = await _context.PostFiles
            .AsNoTracking()
            .Where(pf => pf.LibraryId == id && pf.Post.PostFiles.Any(other => other.LibraryId != id))
            .Select(pf => pf.PostId)
            .Distinct()
            .ToListAsync();

        _context.Libraries.Remove(library);
        await _context.SaveChangesAsync();
        await PostFileWriter.DeleteEmptyPostsAsync(_context, CancellationToken.None);
        await ReconcileSurvivingFolderTagsAsync(sharedPostIds);
        await transaction.CommitAsync();

        return Result.Success();
    }

    public async Task<Result<LibraryDto>> RenameLibraryAsync(int id, RenameLibraryDto dto)
    {
        var library = await _context.Libraries.FindAsync(new object[] { id });
        if (library == null)
        {
            return Result<LibraryDto>.Failure(OperationError.NotFound, "Library not found.");
        }

        library.Name = dto.Name.Trim();
        await _context.SaveChangesAsync();

        return Result<LibraryDto>.Success(await BuildLibraryDtoAsync(library, CancellationToken.None));
    }

    public async Task<Result<LibraryDto>> SetLibraryKindAsync(int id, SetLibraryKindDto dto)
    {
        var library = await _context.Libraries.FindAsync(new object[] { id });
        if (library == null)
        {
            return Result<LibraryDto>.Failure(OperationError.NotFound, "Library not found.");
        }

        if (library.Kind != dto.Kind)
        {
            var reconcileJobKey = JobKey.Parse($"reconcile-folder-tags-{id}");
            if (_jobService.IsRunning(reconcileJobKey))
            {
                return Result<LibraryDto>.Failure(OperationError.Conflict, "Folder tags are still updating for this library.");
            }

            library.Kind = dto.Kind;
            await _context.SaveChangesAsync();

            await _jobService.StartJobAsync(
                reconcileJobKey,
                async ctx =>
                {
                    using var scope = _scopeFactory.CreateScope();
                    var syncService = scope.ServiceProvider.GetRequiredService<ILibrarySyncProcessor>();
                    ctx.Reporter.Report("Reconciling folder tags...");
                    await syncService.ReconcileLibraryFolderTagsAsync(id, ctx.CancellationToken);
                    return "Folder tags reconciled.";
                });
        }

        return Result<LibraryDto>.Success(await BuildLibraryDtoAsync(library, CancellationToken.None));
    }

    private async Task<LibraryDto> BuildLibraryDtoAsync(Library library, CancellationToken cancellationToken)
    {
        var ignoredPaths = await LoadPathPrefixesAsync(
            _context.LibraryIgnoredPaths.Where(p => p.LibraryId == library.Id),
            cancellationToken);
        var autoTagExcludedPaths = await LoadPathPrefixesAsync(
            _context.LibraryAutoTagExcludedPaths.Where(p => p.LibraryId == library.Id),
            cancellationToken);

        return new LibraryDto
        {
            Id = library.Id,
            Name = library.Name,
            Path = library.Path,
            Kind = library.Kind,
            ScanIntervalHours = library.ScanInterval.TotalHours,
            PostCount = await _context.PostFiles.Where(pf => pf.LibraryId == library.Id).Select(pf => pf.PostId).Distinct().CountAsync(cancellationToken),
            TotalSizeBytes = await _context.PostFiles
                .Where(pf => pf.LibraryId == library.Id)
                .Select(pf => (long?)pf.Post.SizeBytes)
                .SumAsync(cancellationToken) ?? 0,
            LastImportDate = await _context.Posts
                .Where(p => p.PostFiles.Any(pf => pf.LibraryId == library.Id))
                .MaxAsync(p => (DateTime?)p.ImportDate, cancellationToken),
            IgnoredPaths = ignoredPaths.GetValueOrDefault(library.Id) ?? [],
            AutoTagExcludedPaths = autoTagExcludedPaths.GetValueOrDefault(library.Id) ?? []
        };
    }

    private async Task<int> DeletePostsInIgnoredPathAsync(int libraryId, string normalizedPathPrefix)
    {
        var postFiles = await _context.PostFiles
            .AsNoTracking()
            .Where(pf => pf.LibraryId == libraryId)
            .Select(pf => new { pf.Id, pf.PostId, pf.RelativePath })
            .ToListAsync();

        var matchingFiles = postFiles
            .Where(pf => RelativePathMatcher.IsWithinPrefix(pf.RelativePath, normalizedPathPrefix))
            .ToList();
        if (matchingFiles.Count == 0)
        {
            return 0;
        }

        var fileIdsToDelete = matchingFiles.Select(pf => pf.Id).ToList();
        var affectedPostIds = matchingFiles.Select(pf => pf.PostId).Distinct().ToList();

        await using var transaction = await _context.Database.BeginTransactionAsync();

        foreach (var batch in fileIdsToDelete.Chunk(BatchSize))
        {
            await _context.PostFiles
                .Where(pf => batch.Contains(pf.Id))
                .ExecuteDeleteAsync();
        }

        var removedPosts = await PostFileWriter.DeleteEmptyPostsAsync(_context, CancellationToken.None);
        await ReconcileSurvivingFolderTagsAsync(affectedPostIds);
        await transaction.CommitAsync();

        return removedPosts;
    }

    private async Task ReconcileSurvivingFolderTagsAsync(IReadOnlyCollection<int> affectedPostIds)
    {
        if (affectedPostIds.Count == 0)
        {
            return;
        }

        foreach (var batch in affectedPostIds.Chunk(BatchSize))
        {
            var survivingPostIds = await _context.Posts
                .AsNoTracking()
                .Where(p => batch.Contains(p.Id))
                .Select(p => p.Id)
                .ToListAsync();

            if (survivingPostIds.Count == 0)
            {
                continue;
            }

            await _folderTaggingService.SyncPostFolderTagsAsync(_context, survivingPostIds);
            await _context.SaveChangesAsync();
            _context.ChangeTracker.Clear();
        }
    }
}
