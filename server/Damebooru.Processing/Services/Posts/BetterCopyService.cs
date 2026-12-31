using System.Globalization;
using Damebooru.Core;
using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Paths;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Services.Files;
using Damebooru.Processing.Services.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Services;

public sealed record BetterCopyContent(HttpResponseMessage Response, string ContentType);

/// <summary>
/// Fetches a post's better copy from the booru that has it, to look at or to replace the post's files with.
/// Replacing works like sorting: the download is staged under a temporary name the watcher ignores, the post is saved
/// with its new content, and only then are the files swapped, so the watcher events that causes change nothing.
/// Every file of the post is replaced and renamed after the booru post, since the old name described the old source.
/// </summary>
public class BetterCopyService
{
    private const string InvalidFileNameChars = "<>:\"/\\|?*";

    private readonly DamebooruDbContext _context;
    private readonly IReadOnlyDictionary<AutoTagProvider, IExternalPostMetadataClient> _clients;
    private readonly IJobService _jobService;
    private readonly IHasherService _hasher;
    private readonly IFileIdentityResolver _fileIdentityResolver;
    private readonly MediaEnrichmentService _mediaEnrichmentService;
    private readonly ILogger<BetterCopyService> _logger;

    public BetterCopyService(
        DamebooruDbContext context,
        IEnumerable<IExternalPostMetadataClient> clients,
        IJobService jobService,
        IHasherService hasher,
        IFileIdentityResolver fileIdentityResolver,
        MediaEnrichmentService mediaEnrichmentService,
        ILogger<BetterCopyService> logger)
    {
        _context = context;
        _clients = clients.ToDictionary(client => client.Provider);
        _jobService = jobService;
        _hasher = hasher;
        _fileIdentityResolver = fileIdentityResolver;
        _mediaEnrichmentService = mediaEnrichmentService;
        _logger = logger;
    }

    public async Task<Result<BetterCopyContent>> OpenAsync(int postId, AutoTagProvider provider, CancellationToken cancellationToken)
    {
        var found = await FindAsync(postId, provider, cancellationToken);
        if (!found.IsSuccess(out var copy, out var error))
        {
            return error;
        }

        try
        {
            var response = await copy.Client.GetFileAsync(copy.Url, cancellationToken);
            return new BetterCopyContent(response, SupportedMedia.GetMimeType(copy.Extension));
        }
        catch (Exception ex) when (IsProviderFailure(ex, cancellationToken))
        {
            return ProviderError(provider, ex);
        }
    }

    public async Task<Result<PostDto>> ReplaceAsync(int postId, AutoTagProvider provider, CancellationToken cancellationToken)
    {
        if (await RunningScans.CheckIdleAsync(_context, _jobService, cancellationToken) is { } busy)
        {
            return busy;
        }

        var post = await _context.Posts
            .Include(p => p.PostFiles)
            .ThenInclude(pf => pf.Library)
            .FirstOrDefaultAsync(p => p.Id == postId, cancellationToken);
        if (post == null)
        {
            return Error.NotFound("Post not found");
        }

        var found = await FindAsync(postId, provider, cancellationToken);
        if (!found.IsSuccess(out var copy, out var findError))
        {
            return findError;
        }

        var plan = await PlanTargetsAsync(post, copy.FileName, cancellationToken);
        if (!plan.IsSuccess(out var targets, out var planError))
        {
            return planError;
        }

        try
        {
            var staged = await StageAsync(copy, targets, cancellationToken);
            if (!staged.IsSuccess(out var hash, out var stageError))
            {
                return stageError;
            }

            var entries = targets.Select(t => (object)t.PostFile).Prepend(post).Select(entity => _context.Entry(entity)).ToList();
            var originalValues = entries.Select(entry => entry.CurrentValues.Clone()).ToList();
            var sizeBytes = new FileInfo(targets[0].StagedPath).Length;
            PostFileWriter.ReplaceContent(post, targets
                .Select(t => (t.PostFile, new FileSnapshot(
                    t.RelativePath,
                    hash,
                    sizeBytes,
                    File.GetLastWriteTimeUtc(t.StagedPath),
                    _fileIdentityResolver.TryResolve(t.StagedPath))))
                .ToList());
            await _context.SaveChangesAsync(cancellationToken);

            if (SwapFiles(targets) is { } swapFailure)
            {
                _logger.LogWarning(swapFailure, "Failed to swap in the {Provider} copy of post {Id}", provider, postId);
                for (var i = 0; i < entries.Count; i++)
                {
                    entries[i].CurrentValues.SetValues(originalValues[i]);
                }

                await _context.SaveChangesAsync(CancellationToken.None);
                return Error.Conflict($"Failed to replace the file: {swapFailure.Message}");
            }
        }
        finally
        {
            StagedFiles.DeleteQuietly(_logger, targets.Select(t => t.StagedPath));
        }

        StagedFiles.DeleteQuietly(_logger, targets.Select(t => t.BackupPath));
        await _mediaEnrichmentService.EnrichAsync(post, targets[0].FullPath, CancellationToken.None);
        await _context.SaveChangesAsync(CancellationToken.None);
        return (await PostDtoLoader.LoadPostAsync(_context, postId, CancellationToken.None))!;
    }

    private async Task<Result<BooruCopy>> FindAsync(int postId, AutoTagProvider provider, CancellationToken cancellationToken)
    {
        var externalPostId = await BetterCopies.Matches(_context)
            .Where(match => match.PostId == postId && match.Booru == provider)
            .Select(match => (long?)match.ExternalPostId)
            .FirstOrDefaultAsync(cancellationToken);
        if (externalPostId == null || !_clients.TryGetValue(provider, out var client))
        {
            return Error.NotFound($"{provider} has no better copy of this post.");
        }

        ExternalPostDetails? details;
        try
        {
            details = await client.GetPostDetailsAsync(externalPostId.Value, cancellationToken);
        }
        catch (Exception ex) when (IsProviderFailure(ex, cancellationToken))
        {
            return ProviderError(provider, ex);
        }

        if (details == null)
        {
            return Error.NotFound($"The {provider} post no longer exists.");
        }

        // Boorus leave the URL out for files the account isn't allowed to see.
        if (details.File?.Url is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return Error.NotFound($"{provider} doesn't link the file. Viewing it may need an account.");
        }

        var extension = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        if (!SupportedMedia.IsSupported(extension))
        {
            return Error.InvalidInput($"The {provider} file is {extension}, which isn't supported.");
        }

        return new BooruCopy(client, url, extension, BuildFileName(details, extension));
    }

    private async Task<Result<List<Target>>> PlanTargetsAsync(Post post, string fileName, CancellationToken cancellationToken)
    {
        var targets = new List<Target>();
        foreach (var postFile in post.PostFiles.OrderBy(pf => pf.Id))
        {
            if (!SafeSubpathResolver.TryResolve(postFile.Library.Path, postFile.RelativePath, out var originalPath) || !File.Exists(originalPath))
            {
                return Error.NotFound($"{postFile.RelativePath} is missing on disk.");
            }

            var separator = postFile.RelativePath.LastIndexOf('/');
            var relativePath = separator < 0 ? fileName : $"{postFile.RelativePath[..separator]}/{fileName}";
            if (targets.Any(t => t.PostFile.LibraryId == postFile.LibraryId && string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase)))
            {
                return Error.Conflict($"Two files of this post would both become {relativePath}.");
            }

            var directory = Path.GetDirectoryName(originalPath)!;
            var fullPath = Path.Combine(directory, fileName);
            var keepsName = string.Equals(relativePath, postFile.RelativePath, StringComparison.OrdinalIgnoreCase);
            if (!keepsName && await StagedFiles.IsTakenAsync(_context, postFile.LibraryId, relativePath, fullPath, cancellationToken))
            {
                return Error.Conflict($"{relativePath} already exists in {postFile.Library.Name}.");
            }

            targets.Add(new Target(
                postFile,
                originalPath,
                relativePath,
                fullPath,
                StagedFiles.NewPath(directory, "replace"),
                StagedFiles.NewPath(directory, "replaced")));
        }

        return targets.Count > 0 ? targets : Error.NotFound("Post has no files.");
    }

    /// <summary>
    /// Downloads the copy next to every file it replaces, each keeping its original's modification time so sorting by it doesn't change.
    /// </summary>
    /// <returns>The content hash of the download.</returns>
    private async Task<Result<string>> StageAsync(BooruCopy copy, IReadOnlyList<Target> targets, CancellationToken cancellationToken)
    {
        var downloadPath = targets[0].StagedPath;
        try
        {
            using var response = await copy.Client.GetFileAsync(copy.Url, cancellationToken);
            await using var output = File.Create(downloadPath);
            await response.Content.CopyToAsync(output, cancellationToken);
        }
        catch (Exception ex) when (IsProviderFailure(ex, cancellationToken))
        {
            return ProviderError(copy.Client.Provider, ex);
        }

        var hash = await _hasher.ComputeContentHashAsync(downloadPath, cancellationToken);
        if (await PostFileWriter.FindPostByHashAsync(_context, hash, cancellationToken) is { } existing)
        {
            return Error.Conflict($"That file is already in the library as post #{existing.Id}.");
        }

        foreach (var target in targets)
        {
            if (target.StagedPath != downloadPath)
            {
                FileContentCopier.Copy(downloadPath, target.StagedPath);
            }

            File.SetLastWriteTimeUtc(target.StagedPath, File.GetLastWriteTimeUtc(target.OriginalPath));
        }

        return hash;
    }

    /// <summary>
    /// Moves each original aside and its staged replacement into place; on failure, puts the originals back.
    /// </summary>
    /// <returns>The failure, after the files were restored.</returns>
    private Exception? SwapFiles(IReadOnlyList<Target> targets)
    {
        var swapped = new List<Target>();
        try
        {
            foreach (var target in targets)
            {
                File.Move(target.OriginalPath, target.BackupPath);
                swapped.Add(target);
                File.Move(target.StagedPath, target.FullPath);
            }

            return null;
        }
        catch (Exception ex)
        {
            foreach (var target in Enumerable.Reverse(swapped))
            {
                try
                {
                    if (!File.Exists(target.StagedPath) && File.Exists(target.FullPath))
                    {
                        File.Delete(target.FullPath);
                    }

                    File.Move(target.BackupPath, target.OriginalPath);
                }
                catch (Exception restoreEx)
                {
                    _logger.LogError(restoreEx, "Failed to restore {Path} from {BackupPath}", target.OriginalPath, target.BackupPath);
                }
            }

            return ex;
        }
    }

    private static string BuildFileName(ExternalPostDetails details, string extension)
    {
        var artists = details.Tags.Where(t => t.Category == TagCategoryKind.Artist).Select(t => t.Name).ToList();
        var parts = new List<string> { details.Provider.ToString().ToLowerInvariant() };
        if (artists.Count > 0)
        {
            parts.Add(string.Join(", ", artists));
        }

        parts.Add(details.PostId.ToString(CultureInfo.InvariantCulture));
        var name = string.Join(" - ", parts);
        return string.Concat(name.Select(c => InvalidFileNameChars.Contains(c) || char.IsControl(c) ? '_' : c)) + extension;
    }

    private static bool IsProviderFailure(Exception ex, CancellationToken cancellationToken)
        => ex is ExternalProviderException or HttpRequestException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    private static Error ProviderError(AutoTagProvider provider, Exception ex)
        => Error.ServiceUnavailable(ex is TaskCanceledException ? $"{provider} didn't respond in time." : ex.Message);

    private sealed record BooruCopy(IExternalPostMetadataClient Client, string Url, string Extension, string FileName);

    private sealed record Target(
        PostFile PostFile,
        string OriginalPath,
        string RelativePath,
        string FullPath,
        string StagedPath,
        string BackupPath);
}
