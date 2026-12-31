using Damebooru.Core.Entities;
using Damebooru.Data;

namespace Damebooru.Processing.Services;

internal static class BetterCopies
{
    // Matches whose booru file has more pixels than the post. An identical file has the same size, so it never counts.
    public static IQueryable<PostBooruMatch> Matches(DamebooruDbContext dbContext)
        => dbContext.PostBooruMatches.Where(match => match.Status != BooruMatchStatus.Rejected
            && (long?)match.FileWidth * match.FileHeight > (long?)match.Post.Width * match.Post.Height);
}
