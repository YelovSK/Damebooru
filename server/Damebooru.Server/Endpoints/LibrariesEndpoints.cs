using Damebooru.Core.DTOs;
using Damebooru.Processing.Services;
using Damebooru.Processing.Services.Files;
using Damebooru.Server.Extensions;

namespace Damebooru.Server.Endpoints;

public static class LibrariesEndpoints
{
    public static RouteGroupBuilder MapLibrariesEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/libraries");

        group.MapGet("/", async (LibraryService libraryService, CancellationToken ct) =>
            Results.Ok(await libraryService.GetLibrariesAsync(ct)));

        group.MapGet("/directory-suggestions", (string? path, DirectorySuggestionService suggestionService) =>
            Results.Ok(suggestionService.Suggest(path)));

        group.MapGet("/{id:int}", (int id, LibraryService libraryService, CancellationToken ct) =>
            libraryService.GetLibraryAsync(id, ct).ToHttpResult())
            .WithName("GetLibrary");

        group.MapPost("/", (CreateLibraryDto dto, LibraryService libraryService) =>
            libraryService.CreateLibraryAsync(dto)
                .ToHttpResult(library => Results.CreatedAtRoute("GetLibrary", new { id = library.Id }, library)));

        group.MapPost("/{id:int}/ignored-paths", (int id, AddLibraryPathPrefixDto dto, LibraryService libraryService) =>
            libraryService.AddIgnoredPathAsync(id, dto).ToHttpResult());

        group.MapDelete("/{id:int}/ignored-paths/{ignoredPathId:int}", (int id, int ignoredPathId, LibraryService libraryService) =>
            libraryService.DeleteIgnoredPathAsync(id, ignoredPathId).ToHttpResult());

        group.MapPost("/{id:int}/auto-tag-excluded-paths", (int id, AddLibraryPathPrefixDto dto, LibraryService libraryService) =>
            libraryService.AddAutoTagExcludedPathAsync(id, dto).ToHttpResult());

        group.MapDelete("/{id:int}/auto-tag-excluded-paths/{excludedPathId:int}", (int id, int excludedPathId, LibraryService libraryService) =>
            libraryService.DeleteAutoTagExcludedPathAsync(id, excludedPathId).ToHttpResult());

        group.MapGet("/{id:int}/browse", (
            int id,
            LibraryBrowseService browseService,
            string? path = null,
            bool recursive = false,
            int page = 1,
            int pageSize = 80,
            CancellationToken ct = default) =>
            browseService.BrowseAsync(id, path, recursive, page, pageSize, ct).ToHttpResult());

        group.MapGet("/{id:int}/folders", (int id, LibraryBrowseService browseService, string? path = null, CancellationToken ct = default) =>
            browseService.GetFoldersAsync(id, path, ct).ToHttpResult());

        group.MapGet("/{id:int}/posts/{postId:int}/around", (
            int id,
            int postId,
            LibraryBrowseService browseService,
            string? path = null,
            int window = 1,
            int? before = null,
            int? after = null,
            FolderPostOrder order = FolderPostOrder.Date,
            CancellationToken ct = default) =>
            browseService.GetPostsAroundAsync(id, postId, path, order, window, before, after, ct).ToHttpResult());

        group.MapPost("/{id:int}/scan", (int id, LibraryService libraryService) =>
            libraryService.ScanLibraryAsync(id)
                .ToHttpResult(jobId => Results.Accepted(value: new { JobId = jobId })));

        group.MapDelete("/{id:int}", (int id, LibraryService libraryService) =>
            libraryService.DeleteLibraryAsync(id).ToHttpResult());

        group.MapPatch("/{id:int}/name", (int id, RenameLibraryDto dto, LibraryService libraryService) =>
            libraryService.RenameLibraryAsync(id, dto).ToHttpResult(_ => Results.NoContent()));

        group.MapPatch("/{id:int}/kind", (int id, SetLibraryKindDto dto, LibraryService libraryService) =>
            libraryService.SetLibraryKindAsync(id, dto).ToHttpResult(_ => Results.NoContent()));

        return group;
    }
}
