using Damebooru.Core.DTOs;
using Damebooru.Core.Entities;
using Damebooru.Processing.Services;
using Damebooru.Server.Extensions;

namespace Damebooru.Server.Endpoints;

public static class TagsEndpoints
{
    public static RouteGroupBuilder MapTagsEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/tags");

        group.MapGet("/implication-suggestions", async (
            TagImplicationService implications,
            int minSharePercent = 95,
            int minPosts = 10,
            TagCategoryKind[]? tagCategories = null,
            TagCategoryKind[]? impliedCategories = null,
            CancellationToken ct = default) =>
            Results.Ok(await implications.GetSuggestionsAsync(
                new TagImplicationSuggestionFilter(minSharePercent, minPosts, tagCategories, impliedCategories), ct)));

        group.MapPost("/implication-suggestions/dismissals", async (TagImplicationPairsDto dto, TagImplicationService implications) =>
        {
            await implications.DismissSuggestionsAsync(dto.Pairs);
            return Results.NoContent();
        });

        group.MapGet("/implications", async (TagImplicationService implications, string? query = null, CancellationToken ct = default) =>
            Results.Ok(await implications.ListAsync(query, ct)));

        group.MapPost("/implications", async (TagImplicationPairsDto dto, TagImplicationService implications) =>
            Results.Ok(await implications.AddManyAsync(dto.Pairs)));

        group.MapPost("/implications/removals", async (TagImplicationPairsDto dto, TagImplicationService implications) =>
        {
            await implications.RemoveManyAsync(dto.Pairs);
            return Results.NoContent();
        });

        group.MapGet("/", async (
            TagService tagService,
            string? query = null,
            int page = 1,
            int pageSize = 100,
            string? sortBy = null,
            string? sortDirection = null,
            CancellationToken ct = default) =>
            Results.Ok(await tagService.GetTagsAsync(query, page, pageSize, sortBy, sortDirection, ct)));

        group.MapPost("/", (CreateTagDto dto, TagService tagService) =>
            tagService.CreateTagAsync(dto).ToHttpResult());

        group.MapPut("/{id:int}", (int id, UpdateTagDto dto, TagService tagService) =>
            tagService.UpdateTagAsync(id, dto).ToHttpResult(_ => Results.NoContent()));

        group.MapPost("/{id:int}/merge", (int id, MergeTagDto dto, TagService tagService) =>
            tagService.MergeTagAsync(id, dto.TargetTagId).ToHttpResult());

        group.MapDelete("/{id:int}", (int id, TagService tagService) =>
            tagService.DeleteTagAsync(id).ToHttpResult());

        group.MapGet("/{id:int}/aliases", (int id, TagService tagService, CancellationToken ct) =>
            tagService.GetAliasesAsync(id, ct).ToHttpResult());

        group.MapPost("/{id:int}/aliases", (int id, AddTagAliasDto dto, TagService tagService) =>
            tagService.AddAliasAsync(id, dto.Name).ToHttpResult());

        group.MapDelete("/{id:int}/aliases/{name}", (int id, string name, TagService tagService) =>
            tagService.RemoveAliasAsync(id, name).ToHttpResult());

        group.MapGet("/{id:int}/implications", (int id, TagImplicationService implications, CancellationToken ct) =>
            implications.GetAsync(id, ct).ToHttpResult());

        group.MapPost("/{id:int}/implications", (int id, AddTagImplicationDto dto, TagImplicationService implications) =>
            implications.AddAsync(id, dto.ImpliedTagId).ToHttpResult());

        group.MapDelete("/{id:int}/implications/{impliedTagId:int}", (int id, int impliedTagId, TagImplicationService implications) =>
            implications.RemoveAsync(id, impliedTagId).ToHttpResult());

        return group;
    }
}
