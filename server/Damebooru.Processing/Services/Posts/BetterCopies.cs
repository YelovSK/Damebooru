using Damebooru.Core.Entities;
using Damebooru.Data;

namespace Damebooru.Processing.Services;

internal static class BetterCopies
{
    // Metadata steps whose booru file has more pixels than the post. An identical file has the same size, so it never counts.
    public static IQueryable<PostAutoTagScanStep> Steps(DamebooruDbContext dbContext)
        => dbContext.PostAutoTagScanSteps.Where(step => step.Kind == AutoTagScanStepKind.Metadata
            && (long?)step.FileWidth * step.FileHeight > (long?)step.Scan.Post.Width * step.Scan.Post.Height);
}
