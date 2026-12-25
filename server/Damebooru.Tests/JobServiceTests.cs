using Damebooru.Core.Interfaces;
using Damebooru.Core.Results;
using Damebooru.Data;
using Damebooru.Processing.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Damebooru.Tests;

public sealed class JobServiceTests : IAsyncLifetime
{
    private static readonly JobKey Key = JobKey.Parse("test-job");

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private ServiceProvider _provider = null!;
    private JobService _jobs = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _provider = new ServiceCollection()
            .AddDbContextFactory<DamebooruDbContext>(options => options.UseSqlite(_connection))
            .BuildServiceProvider();
        var factory = _provider.GetRequiredService<IDbContextFactory<DamebooruDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();
        _jobs = new JobService(NullLogger<JobService>.Instance, factory, []);
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task RunningJob_ReportsProgressAndBlocksSecondRun()
    {
        var reported = new TaskCompletionSource();
        var finish = new TaskCompletionSource();
        var id = ResultAssert.Success(await _jobs.StartJobAsync(Key, async context =>
        {
            context.Reporter.Report("Working...", 3, 10);
            reported.SetResult();
            await finish.Task;
            return "Done.";
        }));
        await reported.Task;

        var running = Assert.Single(_jobs.GetRunningJobs());
        Assert.Equal(id, running.Id);
        Assert.Equal(new JobProgress("Working...", 3, 10), running.Progress);
        var conflict = ResultAssert.Failure(await _jobs.StartJobAsync(Key, _ => throw new InvalidOperationException()));
        Assert.Equal(OperationError.Conflict, conflict.Kind);

        finish.SetResult();
        await AssertOutcomeAsync(id, JobStatus.Completed, "Done.");
    }

    [Fact]
    public async Task ReturnedError_FailsJob()
    {
        var id = ResultAssert.Success(await _jobs.StartJobAsync(Key, _ => Task.FromResult<Result<string>>(Error.InvalidInput("Bad config."))));

        await AssertOutcomeAsync(id, JobStatus.Failed, "Bad config.");
    }

    [Fact]
    public async Task ThrownException_FailsJob()
    {
        var id = ResultAssert.Success(await _jobs.StartJobAsync(Key, _ => throw new InvalidOperationException("Boom.")));

        await AssertOutcomeAsync(id, JobStatus.Failed, "Boom.");
    }

    [Fact]
    public async Task CancelJob_CancelsRun()
    {
        var id = ResultAssert.Success(await _jobs.StartJobAsync(Key, async context =>
        {
            await Task.Delay(Timeout.Infinite, context.CancellationToken);
            return "Done.";
        }));

        _jobs.CancelJob(id);

        await AssertOutcomeAsync(id, JobStatus.Cancelled, "Cancelled by user.");
    }

    private async Task AssertOutcomeAsync(int id, JobStatus status, string result)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (_jobs.IsRunning(Key))
        {
            await Task.Delay(5, timeout.Token);
        }

        var (items, _) = await _jobs.GetJobHistoryAsync();
        var execution = Assert.Single(items);
        Assert.Equal(id, execution.Id);
        Assert.Equal(status, execution.Status);
        Assert.Equal(result, execution.Result);
        Assert.NotNull(execution.EndTime);
    }
}
