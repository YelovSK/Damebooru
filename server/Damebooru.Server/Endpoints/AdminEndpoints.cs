using Damebooru.Core.Interfaces;
using Damebooru.Server.Extensions;

namespace Damebooru.Server.Endpoints;

public static class AdminEndpoints
{
    public static RouteGroupBuilder MapAdminEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/admin");

        group.MapGet("/jobs", (IJobService jobService) => Results.Ok(jobService.GetRunningJobs()));

        group.MapPost("/jobs/scan-all", (IJobService jobService) =>
            jobService.StartJobAsync(JobKeys.ScanAllLibraries)
                .ToHttpResult(jobId => Results.Accepted(value: new { JobId = jobId })));

        group.MapDelete("/jobs/{jobId:int}", (int jobId, IJobService jobService) =>
        {
            jobService.CancelJob(jobId);
            return Results.NoContent();
        });

        return group;
    }
}
