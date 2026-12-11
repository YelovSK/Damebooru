using Damebooru.Core.DTOs;
using Damebooru.Processing.Services;
using Damebooru.Server.Infrastructure;

namespace Damebooru.Server.Endpoints;

public static class StatsEndpoints
{
    public static RouteGroupBuilder MapStatsEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/stats")
            .RequireAuthorization(AuthPolicies.StatsRead);

        group.MapGet("/overview", async (StatsReadService statsReadService, CancellationToken ct) =>
            Results.Ok(await statsReadService.GetOverviewAsync(ct)));

        group.MapGet("/growth", async (
            StatsReadService statsReadService,
            StatsGrowthDateKind dateKind = StatsGrowthDateKind.Imported,
            CancellationToken ct = default) =>
            Results.Ok(await statsReadService.GetGrowthAsync(dateKind, ct)));

        group.MapGet("/storage", async (StatsReadService statsReadService, CancellationToken ct) =>
            Results.Ok(await statsReadService.GetStorageAsync(ct)));

        group.MapGet("/tags", async (StatsReadService statsReadService, CancellationToken ct) =>
            Results.Ok(await statsReadService.GetTagsAsync(ct)));

        group.MapGet("/maintenance", async (StatsReadService statsReadService, CancellationToken ct) =>
            Results.Ok(await statsReadService.GetMaintenanceAsync(ct)));

        return group;
    }
}
