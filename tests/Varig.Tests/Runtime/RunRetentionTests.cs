using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Varig.Runtime;
using Varig.Shared;
using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class RunRetentionTests : IDisposable
{
    private static readonly DateTimeOffset Start = ExecutionHarness.Start;
    private static readonly TimeSpan Retention = TimeSpan.FromDays(1);
    private static readonly TimeSpan CleanupInterval = RunRetention.CleanupInterval;

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly ObservedStore _store = new();
    private readonly ObservableTimeProvider _timeProvider = new(Start);
    private readonly LogRecorder _logs = new();

    [Fact]
    public async Task TheRetentionDeletesTheRunsThatFinishedBeforeTheRetentionPeriodEveryHour()
    {
        // Arrange
        await _store.CreateRunAsync(FinishedRun("old", Start - Retention), _cancellationToken);
        await _store.CreateRunAsync(FinishedRun("recent", Start), _cancellationToken);
        using var retention = CreateRetention(Retention);
        await retention.StartAsync(_cancellationToken);
        await _timeProvider.WaitForTimerAsync(CleanupInterval, _cancellationToken);

        // Act
        _timeProvider.Advance(CleanupInterval);
        await _timeProvider.WaitForTimerAsync(CleanupInterval, _cancellationToken);

        // Assert
        (await _store.GetRunAsync("old", _cancellationToken)).ShouldBeNull();
        (await _store.GetRunAsync("recent", _cancellationToken)).ShouldNotBeNull();
        _logs.Logs.ShouldContain(log =>
            log.EventId.Id == 19 && log.Message == "The retention deleted 1 finished runs and 0 events.");
    }

    [Fact]
    public async Task TheRetentionDeletesTheEventsPublishedBeforeTheRetentionPeriod()
    {
        // Arrange
        await _store.PublishEventAsync(
            new WorkflowEvent
            {
                Id = Guid.NewGuid(),
                EventName = "Confirmed",
                CorrelationKey = "key-1",
                Payload = "{}",
                PublishedAt = Start - Retention,
            },
            _cancellationToken);
        await _store.PublishEventAsync(new WorkflowEvent
        {
            Id = Guid.NewGuid(),
            EventName = "Confirmed",
            CorrelationKey = "key-1",
            Payload = "{}",
            PublishedAt = Start,
        }, _cancellationToken);
        using var retention = CreateRetention(Retention);
        await retention.StartAsync(_cancellationToken);
        await _timeProvider.WaitForTimerAsync(CleanupInterval, _cancellationToken);

        // Act
        _timeProvider.Advance(CleanupInterval);
        await _timeProvider.WaitForTimerAsync(CleanupInterval, _cancellationToken);

        // Assert
        _logs.Logs.ShouldContain(log =>
            log.EventId.Id == 19 && log.Message == "The retention deleted 0 finished runs and 1 events.");
    }

    [Fact]
    public async Task TheRetentionDeletesInBatchesUntilNoExpiredRunIsLeft()
    {
        // Arrange
        foreach (var number in Enumerable.Range(1, 1001))
        {
            await _store.CreateRunAsync(FinishedRun($"run-{number}", Start - Retention), _cancellationToken);
        }

        using var retention = CreateRetention(Retention);
        await retention.StartAsync(_cancellationToken);
        await _timeProvider.WaitForTimerAsync(CleanupInterval, _cancellationToken);

        // Act
        _timeProvider.Advance(CleanupInterval);
        await _timeProvider.WaitForTimerAsync(CleanupInterval, _cancellationToken);

        // Assert
        (await _store.GetRunAsync("run-1001", _cancellationToken)).ShouldBeNull();
        _logs.Logs.ShouldContain(log => log.EventId.Id == 19 && log.Message.Contains("1001 finished runs"));
    }

    [Fact]
    public async Task AFailedRetentionLogsAWarningAndTriesAgainAnHourLater()
    {
        // Arrange
        await _store.CreateRunAsync(FinishedRun("old", Start - Retention), _cancellationToken);
        _store.FailDeletes(1);
        using var retention = CreateRetention(Retention);
        await retention.StartAsync(_cancellationToken);
        await _timeProvider.WaitForTimerAsync(CleanupInterval, _cancellationToken);
        _timeProvider.Advance(CleanupInterval);
        await _timeProvider.WaitForTimerAsync(CleanupInterval, _cancellationToken);
        var afterFailure = await _store.GetRunAsync("old", _cancellationToken);

        // Act
        _timeProvider.Advance(CleanupInterval);
        await _timeProvider.WaitForTimerAsync(CleanupInterval, _cancellationToken);

        // Assert
        afterFailure.ShouldNotBeNull();
        _logs.Logs.ShouldContain(log => log.EventId.Id == 20 && log.Level == LogLevel.Warning);
        (await _store.GetRunAsync("old", _cancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task TheRetentionIsOffWhenFinishedRunsAreKeptForever()
    {
        // Arrange
        using var retention = CreateRetention(retention: null);

        // Act
        await retention.StartAsync(_cancellationToken);

        // Assert
        await retention.ExecuteTask.ShouldNotBeNull().WithinHangGuard();
    }

    [Fact]
    public async Task TheRetentionIsOffWhenTheWorkerIsOff()
    {
        // Arrange
        using var retention = CreateRetention(Retention, workerEnabled: false);

        // Act
        await retention.StartAsync(_cancellationToken);

        // Assert
        await retention.ExecuteTask.ShouldNotBeNull().WithinHangGuard();
    }

    [Fact]
    public async Task TheEngineDeletesTheRunsThatFinishedBeforeTheRetentionPeriodWhenTheApplicationAsks()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<OrderWorkflow>("old", new OrderInput("1"), _cancellationToken);
        host.TimeProvider.Advance(TimeSpan.FromDays(31));
        await host.StartAsync<OrderWorkflow>("recent", new OrderInput("2"), _cancellationToken);

        // Act
        var deleted = await host.Services.GetRequiredService<WorkflowEngine>().DeleteExpiredRunsAsync(_cancellationToken);

        // Assert
        deleted.ShouldBe(1);
        (await host.Client.GetRunAsync("old", _cancellationToken)).ShouldBeNull();
        (await host.Client.GetRunAsync("recent", _cancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task TheEngineDeletesNothingWhenFinishedRunsAreKeptForever()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(
            varig =>
            {
                varig.AddWorkflow<OrderWorkflow>();
                varig.FinishedRunRetention = null;
            },
            services => services.AddSingleton<SideEffects>());
        await host.StartAsync<OrderWorkflow>("old", new OrderInput("1"), _cancellationToken);
        host.TimeProvider.Advance(TimeSpan.FromDays(3650));

        // Act
        var deleted = await host.Services.GetRequiredService<WorkflowEngine>().DeleteExpiredRunsAsync(_cancellationToken);

        // Assert
        deleted.ShouldBe(0);
        (await host.Client.GetRunAsync("old", _cancellationToken)).ShouldNotBeNull();
    }

    public void Dispose() => _logs.Dispose();

    private static WorkflowRun FinishedRun(string id, DateTimeOffset finishedAt) => new()
    {
        Id = id,
        WorkflowName = "Workflow",
        Input = "{}",
        Status = WorkflowStatus.Completed,
        CreatedAt = finishedAt,
        FinishedAt = finishedAt,
        Result = "1",
    };

    private RunRetention CreateRetention(TimeSpan? retention, bool workerEnabled = true) => new(
        _store,
        new VarigOptions { FinishedRunRetention = retention, WorkerEnabled = workerEnabled },
        _timeProvider,
        _logs);
}
