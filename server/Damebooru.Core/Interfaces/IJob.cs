using Damebooru.Core.Results;

namespace Damebooru.Core.Interfaces;

public enum JobMode
{
    Missing,
    All,
}

public interface IJobReporter
{
    /// <summary>
    /// Replaces the job's whole progress; numbers left out mean indeterminate.
    /// </summary>
    void Report(string activity, int? current = null, int? total = null);
}

public sealed class NullJobReporter : IJobReporter
{
    public static readonly NullJobReporter Instance = new();

    private NullJobReporter() { }

    public void Report(string activity, int? current = null, int? total = null) { }
}

public sealed record JobContext
{
    public CancellationToken CancellationToken { get; init; }
    public IJobReporter Reporter { get; init; } = NullJobReporter.Instance;
    public JobMode Mode { get; init; } = JobMode.Missing;
}

public interface IJob
{
    int DisplayOrder { get; }
    JobKey Key { get; }
    string Name { get; }
    string Description { get; }
    bool SupportsAllMode { get; }
    /// <returns>The summary shown once the job completes, or why it failed.</returns>
    Task<Result<string>> ExecuteAsync(JobContext context);
}

/// <summary>
/// A job that can run on a schedule. Jobs that only implement <see cref="IJob"/> are manual-only.
/// </summary>
public interface IScheduledJob : IJob
{
    /// <summary>
    /// The cron expression a new, disabled schedule starts with.
    /// </summary>
    string DefaultCron { get; }
}
