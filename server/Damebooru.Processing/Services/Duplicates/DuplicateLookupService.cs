using Damebooru.Core;
using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Services.Duplicates;

public class DuplicateLookupService
{
    private const int MaxPerceptualMatches = 50;

    private readonly DamebooruDbContext _context;
    private readonly IHasherService _hasherService;
    private readonly ISimilarityService _similarityService;
    private readonly DuplicateDetectionSettingsService _settingsService;
    private readonly ILogger<DuplicateLookupService> _logger;

    public DuplicateLookupService(
        DamebooruDbContext context,
        IHasherService hasherService,
        ISimilarityService similarityService,
        DuplicateDetectionSettingsService settingsService,
        ILogger<DuplicateLookupService> logger)
    {
        _context = context;
        _hasherService = hasherService;
        _similarityService = similarityService;
        _settingsService = settingsService;
        _logger = logger;
    }

    public async Task<Result<DuplicateLookupResponseDto>> LookupAsync(
        Func<Stream> openReadStream,
        string fileName,
        string? contentType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(openReadStream);

        await using var hashStream = openReadStream();
        var contentHash = await _hasherService.ComputeContentHashAsync(hashStream, cancellationToken);
        var normalizedContentType = string.IsNullOrWhiteSpace(contentType)
            ? GetFallbackContentType(fileName)
            : contentType.Trim();

        var response = await CreateExactLookupResponseAsync(
            fileName,
            normalizedContentType,
            TryResolveLength(hashStream),
            contentHash,
            cancellationToken);

        if (!IsImageLike(fileName, normalizedContentType))
        {
            response.PerceptualUnavailableReason = "Perceptual matching is only available for image uploads.";
            return Result<DuplicateLookupResponseDto>.Success(response);
        }

        PdqHashWords uploadHashWords;
        try
        {
            await using var similarityStream = openReadStream();
            var hashes = await _similarityService.ComputeHashesAsync(similarityStream, cancellationToken);
            if (!PdqHashMatchHelper.TryParseHex256(hashes.PdqHash256, out uploadHashWords))
            {
                response.PerceptualUnavailableReason = "Could not parse the uploaded image hash.";
                return Result<DuplicateLookupResponseDto>.Success(response);
            }

            response.PerceptualHashComputed = true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to compute perceptual hash for uploaded file {FileName}", fileName);
            response.PerceptualUnavailableReason = "Could not compute a perceptual hash for this upload.";
            return Result<DuplicateLookupResponseDto>.Success(response);
        }

        var duplicateSettings = await _settingsService.GetAsync(cancellationToken);

        var candidates = await _context.Posts
            .AsNoTracking()
            .Where(p => p.ContentType.StartsWith("image/") && !string.IsNullOrEmpty(p.PdqHash256))
            .Where(p => p.ContentHash != contentHash)
            .Select(p => new { p.Id, PdqHash256 = p.PdqHash256! })
            .ToListAsync(cancellationToken);

        if (candidates.Count == 0)
        {
            response.PerceptualUnavailableReason = "No stored perceptual hashes are available. Run the Compute Similarity job first.";
            return Result<DuplicateLookupResponseDto>.Success(response);
        }

        var similarityById = new Dictionary<int, int>();
        foreach (var candidate in candidates)
        {
            if (PdqHashMatchHelper.TryParseHex256(candidate.PdqHash256, out var candidateHash)
                && PdqHashMatchHelper.TryComputeSimilarity(
                    uploadHashWords,
                    candidateHash,
                    duplicateSettings.PerceptualSimilarityThresholdPercent,
                    out var similarityPercent))
            {
                similarityById[candidate.Id] = similarityPercent;
            }
        }

        var matchIds = similarityById.Keys.ToList();
        var matches = await ProjectMatches(_context.Posts.Where(p => matchIds.Contains(p.Id)))
            .ToListAsync(cancellationToken);
        foreach (var match in matches)
        {
            match.SimilarityPercent = similarityById[match.Id];
        }

        response.PerceptualMatches = matches
            .OrderByDescending(match => match.SimilarityPercent)
            .ThenByDescending(match => match.Width * match.Height)
            .ThenByDescending(match => match.SizeBytes)
            .ThenByDescending(match => match.FileModifiedDate)
            .ThenByDescending(match => match.Id)
            .Take(MaxPerceptualMatches)
            .ToList();

        return Result<DuplicateLookupResponseDto>.Success(response);
    }

    public async Task<Result<DuplicateLookupResponseDto>> LookupExactByHashAsync(
        DuplicateHashLookupRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.ContentHash))
        {
            return Result<DuplicateLookupResponseDto>.Failure(OperationError.InvalidInput, "Content hash is required.");
        }

        var normalizedContentType = string.IsNullOrWhiteSpace(request.ContentType)
            ? GetFallbackContentType(request.FileName)
            : request.ContentType.Trim();

        var response = await CreateExactLookupResponseAsync(
            request.FileName,
            normalizedContentType,
            request.SizeBytes,
            request.ContentHash.Trim(),
            cancellationToken);
        response.PerceptualUnavailableReason = "Perceptual matching is only available for image uploads.";
        return Result<DuplicateLookupResponseDto>.Success(response);
    }

    private async Task<DuplicateLookupResponseDto> CreateExactLookupResponseAsync(
        string fileName,
        string contentType,
        long sizeBytes,
        string contentHash,
        CancellationToken cancellationToken)
    {
        return new DuplicateLookupResponseDto
        {
            FileName = fileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            ContentHash = contentHash,
            ExactMatches = await ProjectMatches(_context.Posts.Where(p => p.ContentHash == contentHash))
                .ToListAsync(cancellationToken),
        };
    }

    private static IQueryable<DuplicateLookupMatchDto> ProjectMatches(IQueryable<Post> posts)
        => posts
            .AsNoTracking()
            .Select(p => new DuplicateLookupMatchDto
            {
                Id = p.Id,
                LibraryId = p.PostFiles.OrderBy(pf => pf.Id).Select(pf => pf.LibraryId).FirstOrDefault(),
                LibraryName = p.PostFiles.OrderBy(pf => pf.Id).Select(pf => pf.Library.Name).FirstOrDefault() ?? string.Empty,
                RelativePath = p.PostFiles.OrderBy(pf => pf.Id).Select(pf => pf.RelativePath).FirstOrDefault() ?? string.Empty,
                ContentHash = p.ContentHash,
                Width = p.Width,
                Height = p.Height,
                ContentType = p.ContentType,
                SizeBytes = p.SizeBytes,
                ImportDate = p.ImportDate,
                FileModifiedDate = p.FileModifiedDate,
            });

    private static bool IsImageLike(string fileName, string contentType)
    {
        var extension = Path.GetExtension(fileName);
        return SupportedMedia.IsImage(extension)
            || contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetFallbackContentType(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return string.IsNullOrWhiteSpace(extension)
            ? "application/octet-stream"
            : SupportedMedia.GetMimeType(extension);
    }

    private static long TryResolveLength(Stream stream)
    {
        if (!stream.CanSeek)
        {
            return 0;
        }

        return stream.Length;
    }
}
