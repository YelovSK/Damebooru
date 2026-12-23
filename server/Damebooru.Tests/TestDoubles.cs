using Damebooru.Core.Entities;
using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Damebooru.Tests;

internal sealed class IdleJobService : IJobService
{
    public IEnumerable<JobInfo> GetActiveJobs() => [];
    public Task<(List<JobExecution> Items, int Total)> GetJobHistoryAsync(int pageSize = 20, int page = 1, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public IEnumerable<JobDefinition> GetAvailableJobs() => [];
    public bool IsRunning(JobKey jobKey) => false;
    public Task<Result<string>> StartJobAsync(JobKey jobKey, JobMode mode = JobMode.Missing) => throw new NotSupportedException();
    public Task<Result<string>> StartJobAsync(JobKey jobKey, Func<JobContext, Task<string>> execute) => throw new NotSupportedException();
    public void CancelJob(string jobId) => throw new NotSupportedException();
}

internal sealed class TestHostEnvironment(string contentRoot) : IHostEnvironment
{
    public string EnvironmentName { get; set; } = "Test";
    public string ApplicationName { get; set; } = "Damebooru.Tests";
    public string ContentRootPath { get; set; } = contentRoot;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}

internal sealed class StubMediaFileProcessor : IMediaFileProcessor
{
    public Task GenerateImagesAsync(string sourcePath, string previewPath, string thumbnailPath, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task ExtractRepresentativeFrameAsync(string videoPath, string framePath, CancellationToken cancellationToken = default)
        => File.WriteAllTextAsync(framePath, "frame", cancellationToken);

    public Task<MediaMetadata> GetMetadataAsync(string filePath, CancellationToken cancellationToken = default)
        => Task.FromResult(new MediaMetadata { Width = 10, Height = 10 });
}

internal sealed class StubSimilarityService : ISimilarityService
{
    public Task<SimilarityHashes> ComputeHashesAsync(Stream stream, CancellationToken cancellationToken = default)
        => Task.FromResult(new SimilarityHashes(new string('0', 64)));

    public Task<SimilarityHashes> ComputeHashesAsync(string filePath, CancellationToken cancellationToken = default)
        => Task.FromResult(new SimilarityHashes(new string('0', 64)));
}
