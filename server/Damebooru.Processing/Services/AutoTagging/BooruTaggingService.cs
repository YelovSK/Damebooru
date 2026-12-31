using System.Security.Cryptography;
using Damebooru.Core;
using Damebooru.Core.Entities;
using Damebooru.Core.External;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Damebooru.Processing.Services.AutoTagging;

/// <summary>
/// Finds posts on the boorus and copies their tags, sources and rating.
/// A booru's tags on a post only change when that booru answered with a post, or when the user rejects the match.
/// </summary>
public sealed class BooruTaggingService
{
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMinutes(5);

    private readonly DamebooruDbContext _db;
    private readonly IReadOnlyDictionary<AutoTagProvider, IExternalPostDiscoveryClient> _discoveryClients;
    private readonly IReadOnlyDictionary<AutoTagProvider, IExternalPostMetadataClient> _metadataClients;
    private readonly AutoTagDiscoverySettingsService _discoverySettingsService;
    private readonly IMediaFileProcessor _mediaFileProcessor;
    private readonly ILogger<BooruTaggingService> _logger;

    public BooruTaggingService(
        DamebooruDbContext db,
        IEnumerable<IExternalPostDiscoveryClient> discoveryClients,
        IEnumerable<IExternalPostMetadataClient> metadataClients,
        AutoTagDiscoverySettingsService discoverySettingsService,
        IMediaFileProcessor mediaFileProcessor,
        ILogger<BooruTaggingService> logger)
    {
        _db = db;
        _discoveryClients = discoveryClients.ToDictionary(client => client.Provider);
        _metadataClients = metadataClients.ToDictionary(client => client.Provider);
        _discoverySettingsService = discoverySettingsService;
        _mediaFileProcessor = mediaFileProcessor;
        _logger = logger;
    }

    /// <summary>Does whatever is left to do for the post.</summary>
    /// <param name="refresh">Also fetch known matches again, or search again if there are none.</param>
    /// <param name="unavailableProviders">Providers to leave alone for now. A post that needs one next waits.</param>
    public async Task<Result<BooruTagResult>> TagAsync(
        int postId,
        bool refresh = false,
        IReadOnlySet<AutoTagProvider>? unavailableProviders = null,
        CancellationToken cancellationToken = default)
    {
        var post = await LoadPostAsync(postId, cancellationToken);
        if (post == null)
        {
            return Error.NotFound($"Post {postId} was not found.");
        }

        var settings = await _discoverySettingsService.GetAsync(cancellationToken);
        var enabledProviders = AutoTagDiscoverySettingsService.GetEnabledDiscoveryProviders(settings);
        DateTime? refreshSince = refresh ? DateTime.UtcNow : null;
        var result = new BooruTagResult();

        using var image = new SearchImage();
        while (BooruTagPlan.Next(post.ContentHash, post.BooruSearches, post.BooruMatches, enabledProviders, DateTime.UtcNow, refreshSince) is { } step)
        {
            var provider = step switch
            {
                BooruTagStep.Fetch fetch => fetch.Match.Booru,
                BooruTagStep.Search search => search.Provider,
                _ => throw new InvalidOperationException($"Unknown step {step}."),
            };
            if (unavailableProviders?.Contains(provider) == true)
            {
                result.IsPostponed = true;
                break;
            }

            if (step is BooruTagStep.Fetch { Match: var match })
            {
                await FetchAsync(post, match, result, cancellationToken);
            }
            else
            {
                await SearchAsync(post, provider, image, settings.SauceNaoPrivacyMode, result, cancellationToken);
            }

            await _db.SaveChangesAsync(cancellationToken);
        }

        result.HasMatch = post.BooruMatches.Any(match => match.Status != BooruMatchStatus.Rejected);
        return result;
    }

    /// <summary>
    /// Marks the booru's match as the wrong picture and takes back what it added.
    /// Whoever found it can be asked again, since it may know another post, unless its match on the other booru still stands.
    /// </summary>
    public async Task<Result> RejectMatchAsync(int postId, AutoTagProvider booru, CancellationToken cancellationToken = default)
    {
        var post = await LoadPostAsync(postId, cancellationToken);
        if (post?.BooruMatches.FirstOrDefault(m => m.Booru == booru && m.Status != BooruMatchStatus.Rejected) is not { } match)
        {
            return Error.NotFound($"The post has no {booru} match.");
        }

        match.Status = BooruMatchStatus.Rejected;
        match.RetryAtUtc = null;
        match.Error = null;

        await PostTagReconciler.ReconcileAsync(_db, post, ToTagSource(booru), [], cancellationToken);

        PostRatings.Apply(post, null, ToRatingSource(booru));
        foreach (var other in post.BooruMatches.Where(m => m.Status != BooruMatchStatus.Rejected))
        {
            PostRatings.Apply(post, other.Rating, ToRatingSource(other.Booru));
        }

        var url = BooruPostUrl.For(booru, match.ExternalPostId);
        foreach (var source in post.Sources.Where(source => string.Equals(source.Url, url, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            post.Sources.Remove(source);
        }

        if (!post.BooruMatches.Any(other => other.Status != BooruMatchStatus.Rejected && other.FoundBy == match.FoundBy)
            && post.BooruSearches.FirstOrDefault(search => search.Provider == match.FoundBy) is { } search)
        {
            post.BooruSearches.Remove(search);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return new Ok();
    }

    private Task<Post?> LoadPostAsync(int postId, CancellationToken cancellationToken)
        => _db.Posts
            .AsSplitQuery()
            .Include(p => p.PostFiles)
                .ThenInclude(pf => pf.Library)
            .Include(p => p.Sources)
            .Include(p => p.PostTags)
                .ThenInclude(pt => pt.Tag)
            .Include(p => p.BooruSearches)
            .Include(p => p.BooruMatches)
            .FirstOrDefaultAsync(p => p.Id == postId, cancellationToken);

    // All of a post's files have the same content, so any of them will do.
    private static PostFile GetFile(Post post) => post.PostFiles.MinBy(file => file.Id)!;

    private async Task SearchAsync(
        Post post,
        AutoTagProvider provider,
        SearchImage image,
        bool sauceNaoPrivacyMode,
        BooruTagResult result,
        CancellationToken cancellationToken)
    {
        var context = await CreateSearchContextAsync(post, image, sauceNaoPrivacyMode, cancellationToken);
        var search = post.BooruSearches.FirstOrDefault(s => s.Provider == provider);
        if (search == null)
        {
            search = new PostBooruSearch { Provider = provider };
            post.BooruSearches.Add(search);
        }

        search.ContentHash = post.ContentHash;
        search.RetryAtUtc = null;
        search.Error = null;

        ExternalDiscoveryResult? found = null;
        try
        {
            found = await _discoveryClients[provider].DiscoverAsync(context, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailure(ex, "search", post, provider);
            search.Error = ex.Message;
            if (ex is ExternalProviderException { RejectsImage: true })
            {
                search.Outcome = BooruSearchOutcome.ImageRejected;
            }
            else
            {
                result.Failure = ex;
                search.Outcome = BooruSearchOutcome.Failed;
                search.RetryAtUtc = GetRetryTime(ex);
            }
        }

        search.SearchedAtUtc = DateTime.UtcNow;
        if (found != null)
        {
            search.Outcome = ApplySearchResult(post, provider, found, result) ? BooruSearchOutcome.Matched : BooruSearchOutcome.NoMatch;
        }
    }

    /// <returns>Whether the provider knows a booru post that wasn't rejected.</returns>
    private bool ApplySearchResult(Post post, AutoTagProvider provider, ExternalDiscoveryResult found, BooruTagResult result)
    {
        var links = found.Matches
            .Select(link => (link.Url, Reference: _metadataClients.Values
                .Select(client => client.TryParseReference(link.Url, link.Score))
                .FirstOrDefault(reference => reference != null)))
            .Where(link => link.Reference == null || !post.BooruMatches.Any(match =>
                match.Status == BooruMatchStatus.Rejected
                && match.Booru == link.Reference.Provider
                && match.ExternalPostId == link.Reference.ExternalPostId))
            .ToList();
        result.AddedSources += AddSources(post, links.Select(link => link.Url));

        var bestPerBooru = links
            .Select(link => link.Reference)
            .OfType<ExternalPostReference>()
            .GroupBy(reference => reference.Provider)
            .Select(group => group.MaxBy(reference => reference.Score)!)
            .ToList();
        foreach (var reference in bestPerBooru)
        {
            post.BooruMatches.Add(new PostBooruMatch
            {
                Booru = reference.Provider,
                ExternalPostId = reference.ExternalPostId,
                FoundBy = provider,
                Similarity = reference.Score,
            });
        }

        return bestPerBooru.Count > 0;
    }

    private async Task FetchAsync(Post post, PostBooruMatch match, BooruTagResult result, CancellationToken cancellationToken)
    {
        match.RetryAtUtc = null;
        match.Error = null;

        ExternalPostDetails? details = null;
        try
        {
            details = await _metadataClients[match.Booru].GetPostDetailsAsync(match.ExternalPostId, cancellationToken);
            match.Status = details == null ? BooruMatchStatus.Gone : BooruMatchStatus.Fetched;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailure(ex, "fetch", post, match.Booru);
            result.Failure = ex;
            match.Status = BooruMatchStatus.Failed;
            match.Error = ex.Message;
            match.RetryAtUtc = GetRetryTime(ex);
        }

        match.CheckedAtUtc = DateTime.UtcNow;
        if (details != null)
        {
            await ApplyDetailsAsync(post, match, details, result, cancellationToken);
        }
    }

    private async Task ApplyDetailsAsync(
        Post post,
        PostBooruMatch match,
        ExternalPostDetails details,
        BooruTagResult result,
        CancellationToken cancellationToken)
    {
        var tags = await PostTagReconciler.ReconcileAsync(
            _db,
            post,
            ToTagSource(match.Booru),
            details.Tags.Select(tag => new PostTagReconciliationTarget(tag.Name, tag.Category)),
            cancellationToken);
        result.AddedTags += tags.AddedTags;
        result.RemovedTags += tags.RemovedTags;
        result.UpdatedTagCategories += tags.UpdatedTagCategories;
        result.AddedSources += AddSources(post, details.SourceUrls.Append(details.CanonicalUrl));

        match.Rating = details.Rating;
        PostRatings.Apply(post, details.Rating, ToRatingSource(match.Booru));

        // One frame of a video can match a still image, which is never a better copy of the video.
        var file = SupportedMedia.IsVideo(Path.GetExtension(GetFile(post).RelativePath)) && !IsVideoFile(details.File)
            ? null
            : details.File;
        match.FileWidth = file?.Width;
        match.FileHeight = file?.Height;
        match.FileSizeBytes = file?.SizeBytes;
    }

    private static int AddSources(Post post, IEnumerable<string> urls)
    {
        var knownUrls = post.Sources.Select(source => source.Url).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nextOrder = post.Sources.Select(source => source.Order + 1).DefaultIfEmpty(0).Max();
        var added = 0;
        foreach (var url in urls.Select(url => url.Trim()).Where(url => url.Length > 0 && knownUrls.Add(url)))
        {
            post.Sources.Add(new PostSource { Url = url, Order = nextOrder++ });
            added++;
        }

        return added;
    }

    private async Task<PostDiscoveryContext> CreateSearchContextAsync(
        Post post,
        SearchImage image,
        bool sauceNaoPrivacyMode,
        CancellationToken cancellationToken)
    {
        var file = GetFile(post);
        var filePath = Path.Combine(file.Library.Path, file.RelativePath);
        post.Md5Hash ??= await ComputeMd5Async(filePath, cancellationToken);
        if (SupportedMedia.IsVideo(Path.GetExtension(file.RelativePath)))
        {
            image.FramePath ??= await TryExtractFrameAsync(post.Id, filePath, cancellationToken);
        }

        return new PostDiscoveryContext(
            post.Id,
            file.RelativePath,
            image.FramePath == null ? post.ContentType : "image/png",
            image.FramePath ?? filePath,
            post.Md5Hash,
            sauceNaoPrivacyMode);
    }

    /// <returns>The frame's temporary file, or null when the video can't be decoded. Its exact file can still be found by md5.</returns>
    private async Task<string?> TryExtractFrameAsync(int postId, string videoPath, CancellationToken cancellationToken)
    {
        var framePath = Path.Combine(Path.GetTempPath(), $"damebooru-frame-{Guid.NewGuid():N}.png");
        try
        {
            await _mediaFileProcessor.ExtractRepresentativeFrameAsync(videoPath, framePath, cancellationToken);
            return framePath;
        }
        catch (Exception ex)
        {
            File.Delete(framePath);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            _logger.LogWarning(ex, "Failed to extract a frame of post {PostId} ({Path}) to search for", postId, videoPath);
            return null;
        }
    }

    private static async Task<string> ComputeMd5Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(filePath);
        return Convert.ToHexStringLower(await MD5.HashDataAsync(stream, cancellationToken));
    }

    private void LogFailure(Exception exception, string action, Post post, AutoTagProvider provider)
    {
        // A provider refusing a request is expected, so its stack trace says nothing; the message carries what the provider said.
        var stackTraceWorthy = exception is ExternalProviderException ? null : exception;
        _logger.LogWarning(stackTraceWorthy, "Auto-tag {Action} failed for post {PostId} at {Provider}: {Reason}", action, post.Id, provider, exception.Message);
    }

    private static DateTime GetRetryTime(Exception exception)
        => DateTime.UtcNow + ((exception as ExternalProviderException)?.RetryAfter ?? DefaultRetryDelay);

    private static bool IsVideoFile(ExternalPostFile? file)
        => Uri.TryCreate(file?.Url, UriKind.Absolute, out var uri) && SupportedMedia.IsVideo(Path.GetExtension(uri.AbsolutePath));

    private static PostRatingSource ToRatingSource(AutoTagProvider booru)
        => booru switch
        {
            AutoTagProvider.Danbooru => PostRatingSource.Danbooru,
            AutoTagProvider.Gelbooru => PostRatingSource.Gelbooru,
            _ => throw new ArgumentOutOfRangeException(nameof(booru), booru, "Not a booru."),
        };

    internal static PostTagSource ToTagSource(AutoTagProvider booru)
        => booru switch
        {
            AutoTagProvider.Danbooru => PostTagSource.Danbooru,
            AutoTagProvider.Gelbooru => PostTagSource.Gelbooru,
            _ => throw new ArgumentOutOfRangeException(nameof(booru), booru, "Not a booru."),
        };

    /// <summary>Holds the frame extracted from a video, so every provider gets the same one.</summary>
    private sealed class SearchImage : IDisposable
    {
        public string? FramePath { get; set; }

        public void Dispose()
        {
            if (FramePath != null)
            {
                File.Delete(FramePath);
            }
        }
    }
}
