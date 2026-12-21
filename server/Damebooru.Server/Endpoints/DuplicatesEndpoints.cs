using Damebooru.Core.DTOs;
using Damebooru.Processing.Services.Duplicates;
using Damebooru.Server.Extensions;
using Microsoft.AspNetCore.StaticFiles;

namespace Damebooru.Server.Endpoints;

public static class DuplicatesEndpoints
{
    private static readonly FileExtensionContentTypeProvider ContentTypeProvider = new();

    public static RouteGroupBuilder MapDuplicatesEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/duplicates");

        group.MapGet("/", async (DuplicateReadService readService, CancellationToken ct) =>
            Results.Ok(await readService.GetSuggestedGroupsAsync(ct)));

        group.MapGet("/exact", async (DuplicateReadService readService, CancellationToken ct) =>
            Results.Ok(await readService.GetExactDuplicateClustersAsync(ct)));

        group.MapGet("/variants", async (DuplicateReadService readService, CancellationToken ct) =>
            Results.Ok(await readService.GetVariantGroupsAsync(ct)));

        group.MapGet("/compare/{postAId:int}/{postBId:int}", (int postAId, int postBId, DuplicateReadService readService, CancellationToken ct) =>
            readService.GetComparisonAsync(postAId, postBId, ct).ToHttpResult());

        group.MapPost("/lookup", async (IFormFile? file, DuplicateLookupService lookupService, CancellationToken ct) =>
        {
            if (file == null || file.Length <= 0)
            {
                return Results.BadRequest("A non-empty file upload is required.");
            }

            return await lookupService.LookupAsync(file.OpenReadStream, file.FileName, file.ContentType, ct).ToHttpResult();
        })
        .DisableAntiforgery();

        group.MapPost("/lookup/exact", (DuplicateHashLookupRequestDto request, DuplicateLookupService lookupService, CancellationToken ct) =>
            lookupService.LookupExactByHashAsync(request, ct).ToHttpResult());

        group.MapPost("/merge", (MergeDuplicatesRequestDto request, DuplicateWriteService writeService, CancellationToken ct) =>
            writeService.MergeDuplicatesAsync(request.KeepPostId, request.RemovePostIds, request.DeleteFiles, ct).ToHttpResult());

        group.MapPost("/variants", (PostIdsRequestDto request, PostRelationService relationService, CancellationToken ct) =>
            relationService.MarkVariantsAsync(request.PostIds, ct).ToHttpResult());

        group.MapPost("/variants/return-to-review", (PostIdsRequestDto request, PostRelationService relationService, CancellationToken ct) =>
            relationService.ReturnVariantsToReviewAsync(request.PostIds, ct).ToHttpResult());

        group.MapPost("/not-related", (NotRelatedRequestDto request, PostRelationService relationService, CancellationToken ct) =>
            relationService.MarkNotRelatedAsync(request.PostIds, request.OtherPostIds, ct).ToHttpResult());

        group.MapPost("/not-related/return-to-review", (NotRelatedRequestDto request, PostRelationService relationService, CancellationToken ct) =>
            relationService.ReturnNotRelatedToReviewAsync(request.PostIds, request.OtherPostIds, ct).ToHttpResult());

        group.MapDelete("/not-related", async (PostRelationService relationService, CancellationToken ct) =>
            Results.Ok(new ResetNotRelatedResponseDto { Removed = await relationService.ResetNotRelatedAsync(ct) }));

        group.MapPost("/posts/{postId:int}/exclude", (int postId, DuplicateWriteService writeService, CancellationToken ct) =>
            writeService.RemoveDuplicateAsync(postId, deleteFiles: false, ct).ToHttpResult());

        group.MapPost("/posts/{postId:int}/delete", (int postId, DuplicateWriteService writeService, CancellationToken ct) =>
            writeService.RemoveDuplicateAsync(postId, deleteFiles: true, ct).ToHttpResult());

        group.MapPost("/exact/exclude/{postFileId:int}", (int postFileId, DuplicateWriteService writeService, CancellationToken ct) =>
            writeService.ExcludeExactDuplicateFileAsync(postFileId, ct).ToHttpResult());

        group.MapPost("/exact/delete/{postFileId:int}", (int postFileId, DuplicateWriteService writeService, CancellationToken ct) =>
            writeService.DeleteExactDuplicateFileAsync(postFileId, ct).ToHttpResult());

        group.MapGet("/excluded", async (DuplicateReadService readService, CancellationToken ct) =>
            Results.Ok(await readService.GetExcludedFilesAsync(ct)));

        group.MapDelete("/excluded/{id:int}", (int id, DuplicateWriteService writeService) =>
            writeService.UnexcludeFileAsync(id).ToHttpResult());

        group.MapDelete("/excluded", async (DuplicateWriteService writeService, CancellationToken ct) =>
        {
            var removed = await writeService.UnexcludeAllFilesAsync(ct);
            return Results.Ok(new ClearExcludedFilesResponseDto { Removed = removed });
        });

        group.MapGet("/excluded/{id:int}/content", (int id, DuplicateReadService readService, CancellationToken ct) =>
            readService.GetExcludedFileContentPathAsync(id, ct).ToHttpResult(fullPath =>
            {
                if (!ContentTypeProvider.TryGetContentType(fullPath, out var contentType))
                {
                    contentType = "application/octet-stream";
                }

                return Results.File(fullPath, contentType, enableRangeProcessing: true);
            }));

        return group;
    }
}
