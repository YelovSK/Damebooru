using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Processing.Services;
using Damebooru.Processing.Services.AiTagging;
using Damebooru.Processing.Services.AutoTagging;
using Damebooru.Processing.Services.Duplicates;
using Damebooru.Server.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace Damebooru.Server.Endpoints;

public static class PostsEndpoints
{
    public static RouteGroupBuilder MapPostsEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/posts");

        group.MapGet("/", (
            PostReadService readService,
            string? tags = null,
            int offset = 0,
            int limit = 100,
            CancellationToken ct = default) =>
            readService.GetPostsAsync(tags, offset, limit, ct).ToHttpResult());

        group.MapGet("/{id:int}/around", (
            int id,
            PostReadService readService,
            string? tags = null,
            int window = 1,
            int? before = null,
            int? after = null,
            CancellationToken ct = default) =>
            readService.GetPostsAroundAsync(id, tags, window, before, after, ct).ToHttpResult());

        group.MapGet("/{id:int}", (int id, PostReadService readService, CancellationToken ct) =>
            readService.GetPostAsync(id, ct).ToHttpResult());

        group.MapGet("/{id:int}/related", (int id, RelatedPostsService relatedPostsService, CancellationToken ct) =>
            relatedPostsService.GetRelatedPostsAsync(id, ct).ToHttpResult());

        group.MapPut("/{id:int}", (int id, UpdatePostMetadataDto dto, PostWriteService writeService) =>
            writeService.UpdateMetadataAsync(id, dto).ToHttpResult());

        group.MapPost("/{id:int}/tags", (int id, [FromBody] string tagName, PostWriteService writeService) =>
            writeService.AddTagAsync(id, tagName).ToHttpResult());

        group.MapDelete("/{id:int}/tags/{tagName}", (int id, string tagName, PostWriteService writeService) =>
            writeService.RemoveTagAsync(id, tagName).ToHttpResult());

        group.MapPost("/{id:int}/favorite", (int id, PostWriteService writeService) =>
            writeService.FavoriteAsync(id).ToHttpResult());

        group.MapDelete("/{id:int}/favorite", (int id, PostWriteService writeService) =>
            writeService.UnfavoriteAsync(id).ToHttpResult());

        group.MapPut("/{id:int}/rating", (int id, SetPostRatingDto dto, PostWriteService writeService) =>
            writeService.SetRatingAsync(id, dto.Rating).ToHttpResult());

        group.MapGet("/{id:int}/sources", (int id, PostReadService readService, CancellationToken ct) =>
            readService.GetPostAsync(id, ct).ToHttpResult(post => Results.Ok(post.Sources)));

        group.MapPut("/{id:int}/sources", (int id, List<string>? sources, PostWriteService writeService) =>
            writeService.SetSourcesAsync(id, sources ?? []).ToHttpResult());

        group.MapGet("/{id:int}/content", (int id, PostContentService contentService, CancellationToken ct) =>
            contentService.GetPostContentAsync(id, ct)
                .ToHttpResult(descriptor => Results.File(descriptor.FullPath, descriptor.ContentType, enableRangeProcessing: true)));

        group.MapGet("/{id:int}/better-copies/{provider}/content", (
            int id,
            AutoTagProvider provider,
            BetterCopyService betterCopyService,
            CancellationToken ct) =>
            betterCopyService.OpenAsync(id, provider, ct)
                .ToHttpResult(content => Results.Stream(async body =>
                {
                    using var response = content.Response;
                    await response.Content.CopyToAsync(body, ct);
                }, content.ContentType)));

        group.MapPost("/{id:int}/better-copies/{provider}/replace", (
            int id,
            AutoTagProvider provider,
            BetterCopyService betterCopyService,
            CancellationToken ct) =>
            betterCopyService.ReplaceAsync(id, provider, ct).ToHttpResult());

        group.MapGet("/{id:int}/audit", (
            int id,
            PostReadService readService,
            long? beforeId = null,
            int take = 100,
            CancellationToken ct = default) =>
            readService.GetPostAuditAsync(id, beforeId, take, ct).ToHttpResult());

        group.MapPost("/{id:int}/auto-tag", (int id, PostAutoTaggingService autoTaggingService, CancellationToken ct) =>
            autoTaggingService.AutoTagAsync(id, ct).ToHttpResult());

        group.MapGet("/{id:int}/auto-tag/status", (int id, PostAutoTaggingService autoTaggingService, CancellationToken ct) =>
            autoTaggingService.GetStatusAsync(id, ct).ToHttpResult());

        group.MapPost("/{id:int}/ai-tags/preview", (int id, AiTaggingService aiTaggingService, CancellationToken ct) =>
            aiTaggingService.PreviewAsync(id, ct).ToHttpResult());

        group.MapPost("/{id:int}/ai-tags", (int id, AiTaggingService aiTaggingService, CancellationToken ct) =>
            aiTaggingService.ApplyAsync(id, ct).ToHttpResult());

        return group;
    }
}
