using Damebooru.Core.Interfaces;

namespace Damebooru.Core.Entities;

public class JobExecution
{
    public int Id { get; set; }
    public string JobKey { get; set; } = string.Empty;
    public string JobName { get; set; } = string.Empty;
    public JobStatus Status { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime? EndTime { get; set; }

    /// <summary>
    /// The job's summary, or why it didn't complete. Null while it runs.
    /// </summary>
    public string? Result { get; set; }
}
