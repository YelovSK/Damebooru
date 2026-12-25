using Damebooru.Core.DTOs;
using Damebooru.Core.Interfaces;
using Damebooru.Processing.Services;
using Damebooru.Server.Extensions;

namespace Damebooru.Server.Endpoints;

public static class JobsEndpoints
{
    public static RouteGroupBuilder MapJobsEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/jobs");

        group.MapGet("/", (IJobService jobService) =>
        {
            var available = jobService.GetAvailableJobs();
            var running = jobService.GetRunningJobs().ToDictionary(job => job.Key);

            var result = available.Select(job => new JobViewDto
            {
                Key = job.Key.Value,
                Name = job.Name,
                Description = job.Description,
                SupportsAllMode = job.SupportsAllMode,
                Schedulable = job.Schedulable,
                RunningJob = running.GetValueOrDefault(job.Key)
            });

            return Results.Ok(result);
        });

        group.MapPost("/{key}/start", async (string key, IJobService jobService, string mode = "missing") =>
        {
            JobMode jobMode;
            if (mode.Equals("missing", StringComparison.OrdinalIgnoreCase))
            {
                jobMode = JobMode.Missing;
            }
            else if (mode.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                jobMode = JobMode.All;
            }
            else
            {
                return Results.BadRequest("Mode must be either 'missing' or 'all'.");
            }

            if (!JobKey.TryParse(key, out var parsedKey))
            {
                return Results.BadRequest("Invalid job key format.");
            }

            return await jobService.StartJobAsync(parsedKey, jobMode)
                .ToHttpResult(jobId => Results.Ok(new StartJobResponseDto { JobId = jobId }));
        });

        group.MapPost("/{id:int}/cancel", (int id, IJobService jobService) =>
        {
            jobService.CancelJob(id);
            return Results.NoContent();
        });

        group.MapGet("/history", async (IJobService jobService, int pageSize = 20, int page = 1, CancellationToken ct = default) =>
        {
            if (pageSize is < 1 or > 500)
            {
                return Results.BadRequest("Page size must be between 1 and 500.");
            }

            if (page < 1)
            {
                return Results.BadRequest("Page must be at least 1.");
            }

            var (items, total) = await jobService.GetJobHistoryAsync(pageSize, page, ct);
            var progressById = jobService.GetRunningJobs().ToDictionary(job => job.Id, job => job.Progress);

            return Results.Ok(new JobHistoryResponseDto
            {
                Items = items.Select(i => new JobExecutionDto
                {
                    Id = i.Id,
                    JobKey = i.JobKey,
                    JobName = i.JobName,
                    Status = i.Status,
                    StartTime = i.StartTime,
                    EndTime = i.EndTime,
                    Result = i.Result,
                    Progress = progressById.GetValueOrDefault(i.Id)
                }).ToList(),
                Total = total
            });
        });

        group.MapGet("/schedules", async (JobScheduleService scheduleService, CancellationToken ct) =>
            Results.Ok(await scheduleService.GetSchedulesAsync(ct)));

        group.MapPut("/schedules/{id:int}", (int id, ScheduledJobUpdateDto update, JobScheduleService scheduleService) =>
            scheduleService.UpdateScheduleAsync(id, update).ToHttpResult());

        group.MapGet("/cron-preview", (string? expression, JobScheduleService scheduleService, int count = 5) =>
        {
            if (string.IsNullOrWhiteSpace(expression))
            {
                return Results.BadRequest("Expression is required.");
            }

            if (count is < 1 or > 10)
            {
                return Results.BadRequest("Count must be between 1 and 10.");
            }

            return Results.Ok(scheduleService.PreviewCron(expression, count));
        });

        return group;
    }
}
