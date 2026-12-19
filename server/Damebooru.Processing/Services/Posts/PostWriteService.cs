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

    public async Task<Result> AddTagAsync(int postId, string tagName)
    {
        var postExists = await _context.Posts.AnyAsync(p => p.Id == postId);
        if (!postExists) return Error.NotFound("Post not found");

        tagName = Tag.NormalizeName(tagName);
        if (string.IsNullOrEmpty(tagName)) return Error.InvalidInput("Tag name cannot be empty");

        var tag = (await TagResolver.ResolveAsync(_context, [tagName]))[tagName];
        var alreadyAssigned = await _context.PostTags.AnyAsync(pt =>
            pt.PostId == postId
            && pt.TagId == tag.Id
            && pt.Source == PostTagSource.Manual);
        if (alreadyAssigned)
        {
            return Error.Conflict("Tag already assigned");
        }

        _context.PostTags.Add(new PostTag
        {
            PostId = postId,
            Tag = tag,
            Source = PostTagSource.Manual
        });
        await _context.SaveChangesAsync();

        return new Ok();
    }

    public async Task<Result> RemoveTagAsync(int postId, string tagName)
    {
        var postExists = await _context.Posts.AnyAsync(p => p.Id == postId);
        if (!postExists) return Error.NotFound("Post not found");

        tagName = Tag.NormalizeName(tagName);
        if (string.IsNullOrEmpty(tagName)) return Error.InvalidInput("Tag name cannot be empty");

        var postTag = await _context.PostTags
            .Where(pt =>
                pt.PostId == postId
                && pt.Source == PostTagSource.Manual
                && pt.Tag.Name == tagName)
            .FirstOrDefaultAsync();
        if (postTag == null) return Error.NotFound("Tag not found on post");

        _context.PostTags.Remove(postTag);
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

    /// <summary>Sets a manual rating that no other source overrides, or clears the rating so other sources can set it again.</summary>
    public async Task<Result> SetRatingAsync(int postId, PostRating? rating)
    {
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
        post.RatingSource = rating == null ? null : PostRatingSource.Manual;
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

        var normalizedSources = NormalizeSources(sources);

        await _context.PostSources
            .Where(ps => ps.PostId == postId)
            .ExecuteDeleteAsync();

        if (normalizedSources.Count > 0)
        {
            for (var i = 0; i < normalizedSources.Count; i++)
            {
                _context.PostSources.Add(new PostSource
                {
                    PostId = postId,
                    Url = normalizedSources[i],
                    Order = i
                });
            }

            await _context.SaveChangesAsync();
        }

        return new Ok();
    }

    public async Task<Result> UpdateMetadataAsync(int postId, UpdatePostMetadataDto? metadata)
    {
        if (metadata == null)
        {
            return Error.InvalidInput("Request body is required");
        }

        var postExists = await _context.Posts.AnyAsync(p => p.Id == postId);
        if (!postExists)
        {
            return Error.NotFound("Post not found");
        }

        if (metadata.TagsWithSources == null && metadata.Sources == null)
        {
            return new Ok();
        }

        if (metadata.TagsWithSources is { } tagsWithSources)
        {
            var invalidTag = tagsWithSources.FirstOrDefault(tag => !Enum.IsDefined(tag.Source));
            if (invalidTag != null)
            {
                return Error.InvalidInput($"Invalid post tag source '{invalidTag.Source}'.");
            }

            var desiredNameLinks = tagsWithSources
                .Where(tag => tag.Source != PostTagSource.Implication)
                .Select(tag => (Name: Tag.NormalizeName(tag.Name), tag.Source))
                .Where(tag => tag.Name.Length > 0)
                .ToList();
            var tagsByName = await TagResolver.ResolveAsync(_context, desiredNameLinks.Select(link => link.Name));
            var desiredLinks = desiredNameLinks
                .Select(link => (Tag: tagsByName[link.Name], link.Source))
                .ToHashSet();

            var existingPostTags = await _context.PostTags
                .Where(pt => pt.PostId == postId && pt.Source != PostTagSource.Implication)
                .Include(pt => pt.Tag)
                .ToListAsync();
            var existingLinks = existingPostTags
                .Select(pt => (pt.Tag, pt.Source))
                .ToHashSet();

            _context.PostTags.RemoveRange(existingPostTags.Where(pt => !desiredLinks.Contains((pt.Tag, pt.Source))));
            foreach (var (tag, source) in desiredLinks.Where(link => !existingLinks.Contains(link)))
            {
                _context.PostTags.Add(new PostTag
                {
                    PostId = postId,
                    Tag = tag,
                    Source = source
                });
            }
        }

        if (metadata.Sources is { } sources)
        {
            var normalizedSources = NormalizeSources(sources);
            var existingSources = await _context.PostSources
                .Where(ps => ps.PostId == postId)
                .ToListAsync();
            if (existingSources.Count > 0)
            {
                _context.PostSources.RemoveRange(existingSources);
            }

            for (var i = 0; i < normalizedSources.Count; i++)
            {
                _context.PostSources.Add(new PostSource
                {
                    PostId = postId,
                    Url = normalizedSources[i],
                    Order = i
                });
            }
        }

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
