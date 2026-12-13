using Damebooru.Core.DTOs;
using Damebooru.Core.Results;
using Damebooru.Processing.Services;
using Damebooru.Processing.Services.AiTagging;
using Damebooru.Server.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace Damebooru.Server.Endpoints;

public static class InboxEndpoints
{
    public static RouteGroupBuilder MapInboxEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/inbox");

        group.MapPost("/suggestions", async ([FromBody] int[] postIds, FolderSuggestionService suggestionService, CancellationToken ct) =>
            Results.Ok(await suggestionService.SuggestAsync(postIds, ct)));

        group.MapPost("/posts/{postId:int}/predict", async (
            int postId,
            AiTaggingService aiTaggingService,
            FolderSuggestionService suggestionService,
            CancellationToken ct) =>
        {
            if (await aiTaggingService.PredictAsync(postId, ct) is Error error)
            {
                return error.ToErrorResult();
            }

            return Results.Ok((await suggestionService.SuggestAsync([postId], ct)).Single());
        });

        group.MapGet("/suggestions/evaluation", async (FolderSuggestionService suggestionService, int sampleSize = 200, CancellationToken ct = default) =>
            Results.Ok(await suggestionService.EvaluateAsync(Math.Clamp(sampleSize, 1, 2000), ct)));

        group.MapGet("/destinations", async (InboxSortService sortService, CancellationToken ct) =>
            Results.Ok(await sortService.GetDestinationsAsync(ct)));

        group.MapPost("/sort", (SortInboxPostsDto dto, InboxSortService sortService, CancellationToken ct) =>
            sortService.SortAsync(dto, ct).ToHttpResult());

        group.MapPost("/discard", async (DiscardInboxPostsDto dto, InboxSortService sortService, CancellationToken ct) =>
            Results.Ok(await sortService.DiscardAsync(dto, ct)));

        return group;
    }
}
