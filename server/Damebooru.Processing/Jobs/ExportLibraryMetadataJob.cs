using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Jobs;

/// <summary>
/// Writes each library's tags and sources into a JSON Lines file at the library root,
/// so the metadata outlives Damebooru alongside the files it describes.
/// </summary>
public sealed class ExportLibraryMetadataJob : IScheduledJob
{
    public static readonly JobKey JobKey = JobKeys.ExportLibraryMetadata;
    public const string JobName = "Export Library Metadata";
    public const string ExportFileName = "damebooru-metadata.jsonl";

    private const int BatchSize = 1000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Keeps non-ASCII tag names readable; the file is never embedded in HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ExportLibraryMetadataJob> _logger;

    public ExportLibraryMetadataJob(IServiceScopeFactory scopeFactory, ILogger<ExportLibraryMetadataJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public int DisplayOrder => 70;
    public JobKey Key => JobKey;
    public string Name => JobName;
    public string Description => $"Writes tags and sources of each library's files to {ExportFileName} in the library root.";
    public bool SupportsAllMode => false;
    public string DefaultCron => "15 4 * * *";

    public async Task<string> ExecuteAsync(JobContext context)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DamebooruDbContext>();

        var libraries = await db.Libraries
            .AsNoTracking()
            .OrderBy(l => l.Id)
            .ToListAsync(context.CancellationToken);

        var exportedFiles = 0;
        var failedLibraries = 0;

        for (var index = 0; index < libraries.Count; index++)
        {
            var library = libraries[index];
            context.Reporter.Report($"Exporting {library.Name}...", index, libraries.Count);

            if (!Directory.Exists(library.Path))
            {
                failedLibraries++;
                _logger.LogWarning("Skipping metadata export for {Library}: {Path} is not reachable", library.Name, library.Path);
                continue;
            }

            try
            {
                exportedFiles += await ExportLibraryAsync(db, library, context.CancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failedLibraries++;
                _logger.LogWarning(ex, "Failed to export metadata for {Library}", library.Name);
            }
        }

        return $"Exported {exportedFiles} files from {libraries.Count - failedLibraries} libraries ({failedLibraries} failed).";
    }

    private static async Task<int> ExportLibraryAsync(DamebooruDbContext db, Library library, CancellationToken cancellationToken)
    {
        var exportPath = Path.Combine(library.Path, ExportFileName);
        var tempPath = Path.Combine(library.Path, $".damebooru-export-{Guid.NewGuid():N}.tmp");
        var count = 0;

        try
        {
            await using (var writer = new StreamWriter(tempPath, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                var after = string.Empty;
                while (true)
                {
                    var batch = await LoadBatchAsync(db, library.Id, after, cancellationToken);
                    foreach (var row in batch)
                    {
                        await writer.WriteLineAsync(JsonSerializer.Serialize(ToEntry(row), JsonOptions));
                    }

                    count += batch.Count;
                    if (batch.Count < BatchSize)
                    {
                        break;
                    }

                    after = batch[^1].Path;
                }
            }

            File.Move(tempPath, exportPath, overwrite: true);
            return count;
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    private static Task<List<ExportRow>> LoadBatchAsync(
        DamebooruDbContext db,
        int libraryId,
        string after,
        CancellationToken cancellationToken)
        => db.PostFiles
            .AsNoTracking()
            .Where(pf => pf.LibraryId == libraryId && string.Compare(pf.RelativePath, after) > 0)
            .Where(pf => pf.Post.IsFavorite
                || pf.Post.Rating != null
                || pf.Post.Sources.Any()
                || pf.Post.PostTags.Any(pt => pt.Source != PostTagSource.Folder))
            .OrderBy(pf => pf.RelativePath)
            .Take(BatchSize)
            .Select(pf => new ExportRow(
                pf.RelativePath,
                pf.Post.ContentHash,
                pf.Post.SizeBytes,
                pf.Post.IsFavorite,
                pf.Post.Rating,
                pf.Post.PostTags
                    .Where(pt => pt.Source != PostTagSource.Folder)
                    .Select(pt => new ExportTag(pt.Tag.Name, pt.Tag.Category))
                    .ToList(),
                pf.Post.Sources
                    .OrderBy(s => s.Order)
                    .Select(s => s.Url)
                    .ToList()))
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

    private static ExportEntry ToEntry(ExportRow row) => new(
        row.Path,
        row.ContentHash,
        row.SizeBytes,
        row.IsFavorite ? true : null,
        row.Rating?.ToString().ToLowerInvariant(),
        row.Tags
            .DistinctBy(t => t.Name)
            .GroupBy(t => t.Category)
            .OrderBy(g => g.Key)
            .ToDictionary(
                g => g.Key.ToString().ToLowerInvariant(),
                g => g.Select(t => t.Name).Order(StringComparer.Ordinal).ToList()),
        row.Sources);

    private sealed record ExportTag(string Name, TagCategoryKind Category);

    private sealed record ExportRow(
        string Path,
        string ContentHash,
        long SizeBytes,
        bool IsFavorite,
        PostRating? Rating,
        List<ExportTag> Tags,
        List<string> Sources);

    private sealed record ExportEntry(
        string Path,
        string Hash,
        long Size,
        bool? Favorite,
        string? Rating,
        Dictionary<string, List<string>> Tags,
        List<string> Sources);
}
