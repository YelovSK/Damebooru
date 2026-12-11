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
            Results.Ok(await readService.GetDuplicateGroupsAsync(ct)));

        group.MapGet("/exact", async (DuplicateReadService readService, CancellationToken ct) =>
            Results.Ok(await readService.GetExactDuplicateClustersAsync(ct)));

        group.MapGet("/resolved", async (DuplicateReadService readService, CancellationToken ct) =>
            Results.Ok(await readService.GetResolvedDuplicateGroupsAsync(ct)));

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

        group.MapPost("/{groupId:int}/keep-all", (int groupId, DuplicateWriteService writeService) =>
            writeService.KeepAllAsync(groupId).ToHttpResult());

        group.MapPost("/{groupId:int}/mark-unresolved", (int groupId, DuplicateWriteService writeService, CancellationToken ct) =>
            writeService.MarkUnresolvedAsync(groupId, ct).ToHttpResult());

        group.MapPost("/resolved/mark-all-unresolved", async (DuplicateWriteService writeService, CancellationToken ct) =>
            Results.Ok(await writeService.MarkAllUnresolvedAsync(ct)));

        group.MapPost("/{groupId:int}/auto-resolve", (int groupId, DuplicateWriteService writeService, CancellationToken ct) =>
            writeService.AutoResolveGroupAsync(groupId, ct).ToHttpResult());

        group.MapPost("/{groupId:int}/exclude/{postId:int}", (int groupId, int postId, DuplicateWriteService writeService, CancellationToken ct) =>
            writeService.ExcludeDuplicatePostAsync(groupId, postId, ct).ToHttpResult());

        group.MapPost("/{groupId:int}/delete/{postId:int}", (int groupId, int postId, DuplicateWriteService writeService, CancellationToken ct) =>
            writeService.DeleteDuplicatePostAsync(groupId, postId, ct).ToHttpResult());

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
