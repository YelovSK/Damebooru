using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace Damebooru.Processing.Services;

public class JobService : IJobService
{
    private readonly ConcurrentDictionary<JobKey, RunningJob> _runningJobs = new();
    private readonly SemaphoreSlim _startLock = new(1, 1);
    private readonly ILogger<JobService> _logger;
    private readonly IDbContextFactory<DamebooruDbContext> _dbContextFactory;
    private readonly Dictionary<JobKey, IJob> _registeredJobsByKey;

    public JobService(
        ILogger<JobService> logger, 
        IDbContextFactory<DamebooruDbContext> dbContextFactory,
        IEnumerable<IJob> jobs)
    {
        _logger = logger;
        _dbContextFactory = dbContextFactory;
        _registeredJobsByKey = jobs
            .GroupBy(j => j.Key)
            .ToDictionary(g => g.Key, g => g.First());
    }

    public IReadOnlyList<RunningJobInfo> GetRunningJobs()
        => _runningJobs.Values
            .Select(job => new RunningJobInfo(job.Id, job.Key, job.Name, job.StartTime, job.Progress))
            .ToList();

    public IEnumerable<JobDefinition> GetAvailableJobs()
    {
        return _registeredJobsByKey.Values
            .OrderBy(j => j.DisplayOrder)
            .ThenBy(j => j.Name, StringComparer.OrdinalIgnoreCase)
            .Select(j => new JobDefinition
            {
                Key = j.Key,
                Name = j.Name,
                Description = j.Description,
                SupportsAllMode = j.SupportsAllMode,
                Schedulable = j is IScheduledJob
            });
    }

    public async Task<(List<JobExecution> Items, int Total)> GetJobHistoryAsync(int pageSize = 20, int page = 1, CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        
        var query = dbContext.JobExecutions.AsNoTracking().OrderByDescending(j => j.StartTime);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    public bool IsRunning(JobKey jobKey) => _runningJobs.ContainsKey(jobKey);

    public async Task<Result<int>> StartJobAsync(JobKey jobKey, JobMode mode = JobMode.Missing)
    {
        if (!_registeredJobsByKey.TryGetValue(jobKey, out var job))
        {
            return Error.NotFound($"Job '{jobKey.Value}' not found.");
        }

        if (mode == JobMode.All && !job.SupportsAllMode)
        {
            return Error.InvalidInput($"Job '{job.Name}' does not support mode 'all'.");
        }

        return await StartJobInternalAsync(job.Key, job.Name, context => job.ExecuteAsync(context with { Mode = mode }));
    }

    public Task<Result<int>> StartJobAsync(JobKey jobKey, Func<JobContext, Task<Result<string>>> execute)
        => StartJobInternalAsync(jobKey, jobKey.Value, execute);

    public void CancelJob(int id)
        => _runningJobs.Values.FirstOrDefault(job => job.Id == id)?.Cancellation.Cancel();

    private async Task<Result<int>> StartJobInternalAsync(JobKey jobKey, string jobName, Func<JobContext, Task<Result<string>>> execute)
    {
        RunningJob job;
        await _startLock.WaitAsync();
        try
        {
            if (_runningJobs.ContainsKey(jobKey))
            {
                return Error.Conflict($"Job '{jobName}' is already running.");
            }

            var execution = new JobExecution
            {
                JobKey = jobKey.Value,
                JobName = jobName,
                Status = JobStatus.Running,
                StartTime = DateTime.UtcNow,
            };
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            dbContext.JobExecutions.Add(execution);
            await dbContext.SaveChangesAsync();

            job = new RunningJob(execution.Id, jobKey, jobName, execution.StartTime);
            _runningJobs[jobKey] = job;
        }
        finally
        {
            _startLock.Release();
        }

        _logger.LogInformation("Job started: {Name} ({Id})", job.Name, job.Id);
        _ = Task.Run(() => RunAsync(job, execute));
        return job.Id;
    }

    private async Task RunAsync(RunningJob job, Func<JobContext, Task<Result<string>>> execute)
    {
        var (status, result) = await ExecuteAsync(job, execute);

        try
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            await dbContext.JobExecutions
                .Where(execution => execution.Id == job.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(execution => execution.Status, status)
                    .SetProperty(execution => execution.EndTime, DateTime.UtcNow)
                    .SetProperty(execution => execution.Result, result));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the result of job {Name} ({Id})", job.Name, job.Id);
        }

        // Only after saving, so whoever sees that the job is gone can already read its result.
        _runningJobs.TryRemove(job.Key, out _);
    }

    private async Task<(JobStatus Status, string Result)> ExecuteAsync(RunningJob job, Func<JobContext, Task<Result<string>>> execute)
    {
        try
        {
            var result = await execute(new JobContext { CancellationToken = job.Cancellation.Token, Reporter = job });
            if (result.IsSuccess(out var summary, out var error))
            {
                return (JobStatus.Completed, summary);
            }

            _logger.LogWarning("Job failed: {Name} ({Id}): {Message}", job.Name, job.Id, error.Message);
            return (JobStatus.Failed, error.Message);
        }
        catch (OperationCanceledException) when (job.Cancellation.IsCancellationRequested)
        {
            return (JobStatus.Cancelled, "Cancelled by user.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Job failed: {Name} ({Id})", job.Name, job.Id);
            return (JobStatus.Failed, ex.Message);
        }
    }

    private sealed class RunningJob(int id, JobKey key, string name, DateTime startTime) : IJobReporter
    {
        public int Id => id;
        public JobKey Key => key;
        public string Name => name;
        public DateTime StartTime => startTime;
        public CancellationTokenSource Cancellation { get; } = new();
        public JobProgress Progress { get; private set; } = new("Starting...");

        public void Report(string activity, int? current = null, int? total = null)
            => Progress = new JobProgress(activity, current, total);
    }
}
