using Damebooru.Core.DTOs;
using Damebooru.Processing.Services.AiTagging;
using Damebooru.Processing.Services.AutoTagging;
using Damebooru.Processing.Services.Duplicates;
using Damebooru.Server.Extensions;

namespace Damebooru.Server.Endpoints;

public static class SettingsEndpoints
{
    public static RouteGroupBuilder MapSettingsEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/settings");

        group.MapGet("/auto-tagging", async (AutoTagDiscoverySettingsService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(ct)));

        group.MapPut("/auto-tagging", (AutoTagDiscoverySettingsDto dto, AutoTagDiscoverySettingsService service, CancellationToken ct) =>
            service.UpdateAsync(dto, ct).ToHttpResult());

        group.MapPost("/auto-tagging/saucenao-privacy-preview", async (
            IFormFile? file,
            AutoTagDiscoverySettingsService service,
            CancellationToken ct) =>
        {
            if (file == null || file.Length <= 0)
            {
                return Results.BadRequest("A non-empty image file is required.");
            }

            await using var stream = file.OpenReadStream();
            return await service.PrepareSauceNaoPrivacyPreviewAsync(stream, file.FileName, ct)
                .ToHttpResult(bytes => Results.File(bytes, "image/png"));
        })
        .DisableAntiforgery();

        group.MapGet("/ai-tagging", async (AiTaggingSettingsService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(ct)));

        group.MapPut("/ai-tagging", (AiTaggingSettingsDto dto, AiTaggingSettingsService service, CancellationToken ct) =>
            service.UpdateAsync(dto, ct).ToHttpResult());

        group.MapGet("/duplicates", async (DuplicateDetectionSettingsService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(ct)));

        group.MapPut("/duplicates", (DuplicateDetectionSettingsDto dto, DuplicateDetectionSettingsService service, CancellationToken ct) =>
            service.UpdateAsync(dto, ct).ToHttpResult());

        return group;
    }
}
