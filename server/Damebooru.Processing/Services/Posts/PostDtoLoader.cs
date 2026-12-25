using Damebooru.Core.DTOs;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;

namespace Damebooru.Processing.Services;

internal static class PostDtoLoader
{
    public static async Task<PostDto?> LoadPostAsync(
        DamebooruDbContext dbContext,
        int id,
        CancellationToken cancellationToken)
    {
        var postsById = await LoadPostsByIdAsync(dbContext, [id], cancellationToken);
        return postsById.GetValueOrDefault(id);
    }

    public static async Task<Dictionary<int, PostDto>> LoadPostsByIdAsync(
        DamebooruDbContext dbContext,
        IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return [];
        }

        var posts = await dbContext.Posts
            .AsNoTracking()
            .AsSplitQuery()
            .Where(p => idList.Contains(p.Id))
            .Select(p => new
            {
                Dto = new PostDto
                {
                    Id = p.Id,
                    ContentHash = p.ContentHash,
                    SizeBytes = p.SizeBytes,
                    Width = p.Width,
                    Height = p.Height,
                    ContentType = p.ContentType,
                    ImportDate = p.ImportDate,
                    FileModifiedDate = p.FileModifiedDate,
                    IsFavorite = p.IsFavorite,
                    Rating = p.Rating,
                    RatingSource = p.RatingSource,
                    Sources = p.Sources.OrderBy(s => s.Order).Select(s => s.Url).ToList(),
                    PostFiles = p.PostFiles
                        .OrderBy(pf => pf.Id)
                        .Select(pf => new PostFileDto
                        {
                            LibraryId = pf.LibraryId,
                            LibraryName = pf.Library.Name,
                            RelativePath = pf.RelativePath,
                            FileModifiedDate = pf.FileModifiedDate,
                        })
                        .ToList(),
                },
                TagLinks = p.PostTags
                    .Select(pt => new PostTagLink(pt.TagId, pt.Tag.Name, pt.Tag.Category, pt.Tag.PostCount, pt.Source))
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        var betterCopies = (await BetterCopies.Steps(dbContext)
                .AsNoTracking()
                .Where(step => idList.Contains(step.Scan.PostId))
                .Select(step => new
                {
                    step.Scan.PostId,
                    Copy = new BetterCopyDto
                    {
                        Provider = step.Provider,
                        Url = step.Scan.Candidates
                            .Where(candidate => candidate.Provider == step.Provider && candidate.ExternalPostId == step.ExternalPostId)
                            .Select(candidate => candidate.CanonicalUrl)
                            .FirstOrDefault() ?? string.Empty,
                        Width = step.FileWidth!.Value,
                        Height = step.FileHeight!.Value,
                        SizeBytes = step.FileSizeBytes,
                    },
                })
                .ToListAsync(cancellationToken))
            .ToLookup(row => row.PostId, row => row.Copy);

        return posts.ToDictionary(p => p.Dto.Id, p =>
        {
            var dto = p.Dto;
            var displayFile = dto.PostFiles.FirstOrDefault();
            dto.LibraryId = displayFile?.LibraryId ?? 0;
            dto.LibraryName = displayFile?.LibraryName ?? string.Empty;
            dto.RelativePath = displayFile?.RelativePath ?? string.Empty;
            dto.Tags = TagDto.FromLinks(p.TagLinks);
            dto.BetterCopies = betterCopies[dto.Id].OrderByDescending(copy => (long)copy.Width * copy.Height).ToList();
            return dto;
        });
    }
}
