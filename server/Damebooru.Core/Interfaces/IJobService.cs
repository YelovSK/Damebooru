using Damebooru.Core.Results;

namespace Damebooru.Core.Interfaces;

public enum JobStatus
{
    Idle,
    Running,
    Completed,
    Failed,
    Cancelled,
}

/// <param name="Id">The id of the run's <see cref="Entities.JobExecution"/>.</param>
public sealed record RunningJobInfo(int Id, JobKey Key, string Name, DateTime StartTime, JobProgress Progress);

public class JobDefinition
{
    public JobKey Key { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool SupportsAllMode { get; set; }
    public bool Schedulable { get; set; }
}

public interface IJobService
{
    IReadOnlyList<RunningJobInfo> GetRunningJobs();
    Task<(List<Entities.JobExecution> Items, int Total)> GetJobHistoryAsync(int pageSize = 20, int page = 1, CancellationToken cancellationToken = default);
    IEnumerable<JobDefinition> GetAvailableJobs();
    bool IsRunning(JobKey jobKey);
    Task<Result<int>> StartJobAsync(JobKey jobKey, JobMode mode = JobMode.Missing);

    /// <summary>
    /// Runs an ad-hoc job that isn't registered as an <see cref="IJob"/>.
    /// </summary>
    Task<Result<int>> StartJobAsync(JobKey jobKey, Func<JobContext, Task<Result<string>>> execute);
    void CancelJob(int id);
}
