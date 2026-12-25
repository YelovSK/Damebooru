using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services;

public class PostWriteService
{
    private readonly DamebooruDbContext _context;

    public PostWriteService(DamebooruDbContext context)
    {
        _context = context;
    }

    /// <param name="sources">Manual by default. Restoring a removed tag passes the sources it had.</param>
    public async Task<Result> AddTagAsync(int postId, string tagName, IReadOnlyCollection<PostTagSource>? sources = null)
    {
        sources ??= [PostTagSource.Manual];
        if (sources.Any(source => !Enum.IsDefined(source) || source == PostTagSource.Implication))
        {
            return Error.InvalidInput("Invalid post tag source.");
        }

        var postExists = await _context.Posts.AnyAsync(p => p.Id == postId);
        if (!postExists) return Error.NotFound("Post not found");

        tagName = Tag.NormalizeName(tagName);
        if (string.IsNullOrEmpty(tagName)) return Error.InvalidInput("Tag name cannot be empty");

        var tag = (await TagResolver.ResolveAsync(_context, [tagName]))[tagName];
        var assignedSources = await _context.PostTags
            .Where(pt => pt.PostId == postId && pt.TagId == tag.Id)
            .Select(pt => pt.Source)
            .ToListAsync();
        var missingSources = sources.Except(assignedSources).ToList();
        if (missingSources.Count == 0)
        {
            return Error.Conflict("Tag already assigned");
        }

        _context.PostTags.AddRange(missingSources.Select(source => new PostTag
        {
            PostId = postId,
            Tag = tag,
            Source = source
        }));
        await _context.SaveChangesAsync();

        return new Ok();
    }

    /// <summary>Removes the tag whatever its sources, except where another tag still implies it.</summary>
    public async Task<Result> RemoveTagAsync(int postId, string tagName)
    {
        var postExists = await _context.Posts.AnyAsync(p => p.Id == postId);
        if (!postExists) return Error.NotFound("Post not found");

        tagName = Tag.NormalizeName(tagName);
        if (string.IsNullOrEmpty(tagName)) return Error.InvalidInput("Tag name cannot be empty");

        var postTags = await _context.PostTags
            .Where(pt =>
                pt.PostId == postId
                && pt.Source != PostTagSource.Implication
                && pt.Tag.Name == tagName)
            .ToListAsync();
        if (postTags.Count == 0) return Error.NotFound("Tag not found on post");

        _context.PostTags.RemoveRange(postTags);
        await _context.SaveChangesAsync();
        return new Ok();
    }

    public async Task<Result> FavoriteAsync(int postId)
    {
        var post = await _context.Posts.FindAsync(postId);
        if (post == null)
        {
            return Error.NotFound("Post not found");
        }

        if (!post.IsFavorite)
        {
            post.IsFavorite = true;
            await _context.SaveChangesAsync();
        }

        return new Ok();
    }

    public async Task<Result> UnfavoriteAsync(int postId)
    {
        var post = await _context.Posts.FindAsync(postId);
        if (post == null)
        {
            return Error.NotFound("Post not found");
        }

        if (post.IsFavorite)
        {
            post.IsFavorite = false;
            await _context.SaveChangesAsync();
        }

        return new Ok();
    }

    /// <summary>Sets the rating, or clears it so any source can set it again.</summary>
    /// <param name="source">Manual by default, which no other source overrides. Undoing a change passes the source the rating had.</param>
    public async Task<Result> SetRatingAsync(int postId, PostRating? rating, PostRatingSource source = PostRatingSource.Manual)
    {
        if (!Enum.IsDefined(source))
        {
            return Error.InvalidInput($"Invalid rating source '{source}'.");
        }

        if (rating is { } value && !Enum.IsDefined(value))
        {
            return Error.InvalidInput($"Invalid rating '{value}'.");
        }

        var post = await _context.Posts.FindAsync(postId);
        if (post == null)
        {
            return Error.NotFound("Post not found");
        }

        post.Rating = rating;
        post.RatingSource = rating == null ? null : source;
        await _context.SaveChangesAsync();
        return new Ok();
    }

    public async Task<Result> SetSourcesAsync(int postId, IEnumerable<string> sources)
    {
        var postExists = await _context.Posts.AnyAsync(p => p.Id == postId);
        if (!postExists)
        {
            return Error.NotFound("Post not found");
        }

        var existingSources = await _context.PostSources
            .Where(ps => ps.PostId == postId)
            .ToListAsync();
        _context.PostSources.RemoveRange(existingSources);
        _context.PostSources.AddRange(NormalizeSources(sources).Select((url, order) => new PostSource
        {
            PostId = postId,
            Url = url,
            Order = order
        }));
        await _context.SaveChangesAsync();

        return new Ok();
    }

    private static List<string> NormalizeSources(IEnumerable<string> sources)
        => sources
            .Select(source => source.Trim())
            .Where(source => !string.IsNullOrWhiteSpace(source))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
