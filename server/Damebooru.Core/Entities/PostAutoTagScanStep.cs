namespace Damebooru.Core.Entities;

public class PostAutoTagScanStep
{
    public int Id { get; set; }

    public int ScanId { get; set; }
    public PostAutoTagScan Scan { get; set; } = null!;

    public AutoTagProvider Provider { get; set; }
    public AutoTagScanStepKind Kind { get; set; }
    public AutoTagScanStepStatus Status { get; set; } = AutoTagScanStepStatus.Pending;
    public int AttemptCount { get; set; }
    public DateTime? LastAttemptAtUtc { get; set; }
    public DateTime? NextRetryAtUtc { get; set; }
    public string? LastError { get; set; }
    public long? ExternalPostId { get; set; }

    /// <summary>The rating of the provider's post, found by a metadata step.</summary>
    public PostRating? Rating { get; set; }

    // The provider's file, found by a metadata step. Gelbooru doesn't report file sizes.
    public int? FileWidth { get; set; }
    public int? FileHeight { get; set; }
    public long? FileSizeBytes { get; set; }
}
