using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Varig.Npgsql.Tests.Fixtures;
using Varig.Shared;
using Varig.Storage;

namespace Varig.Npgsql.Tests;

public sealed class DueRunSignalTests(PostgresServer server)
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PollingInterval = TimeSpan.FromHours(1);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ANewRunWakesTheListeningWorkers()
    {
        // Arrange
        await using var instance = await ListeningInstance.StartAsync(await server.CreateDatabaseAsync());

        // Act
        await instance.Store.CreateRunAsync(NewRun("run-1"), _cancellationToken);

        // Assert
        await Should.NotThrowAsync(instance.WaitForSignalAsync());
    }

    [Fact]
    public async Task AnEventThatWakesAParkedRunWakesTheListeningWorkers()
    {
        // Arrange
        await using var instance = await ListeningInstance.StartAsync(await server.CreateDatabaseAsync());
        var lease = await LeaseNewRunAsync(instance, "run-1");
        await instance.Store.ParkRunAsync(lease, wakeAt: null, [new EventWait
        {
            Name = "wait",
            EventName = "Confirmed",
            CorrelationKey = "key-1",
        }], wakeOnCancel: true, _cancellationToken);

        // Act
        await instance.Store.PublishEventAsync(NewEvent("key-1"), _cancellationToken);

        // Assert
        await Should.NotThrowAsync(instance.WaitForSignalAsync());
    }

    [Fact]
    public async Task AParkThatFindsAStoredEventWakesTheListeningWorkers()
    {
        // Arrange
        await using var instance = await ListeningInstance.StartAsync(await server.CreateDatabaseAsync());
        var lease = await LeaseNewRunAsync(instance, "run-1");
        await instance.Store.PublishEventAsync(NewEvent("key-1"), _cancellationToken);

        // Act
        await instance.Store.ParkRunAsync(lease, wakeAt: null, [new EventWait
        {
            Name = "wait",
            EventName = "Confirmed",
            CorrelationKey = "key-1",
        }], wakeOnCancel: true, _cancellationToken);

        // Assert
        await Should.NotThrowAsync(instance.WaitForSignalAsync());
    }

    [Fact]
    public async Task AReleasedLeaseWakesTheListeningWorkers()
    {
        // Arrange
        await using var instance = await ListeningInstance.StartAsync(await server.CreateDatabaseAsync());
        var lease = await LeaseNewRunAsync(instance, "run-1");

        // Act
        await instance.Store.ReleaseLeaseAsync(lease, _cancellationToken);

        // Assert
        await Should.NotThrowAsync(instance.WaitForSignalAsync());
    }

    [Fact]
    public async Task AWriteThatMakesNoRunDueAtOnceSendsNoNotification()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        await using var services = StoreServices.Create(connectionString, StorePickup.RowLocking);
        var store = services.GetRequiredService<IWorkflowStore>();
        await store.CreateRunAsync(NewRun("run-1"), _cancellationToken);
        var lease = await LeaseAsync(store, Start);
        await using var recorder = await NotificationRecorder.StartAsync(connectionString);

        // Act
        await store.RenewLeaseAsync(lease, Start + LeaseDuration + LeaseDuration, _cancellationToken);
        await store.ParkRunAsync(lease, Start.AddHours(1), [new EventWait
        {
            Name = "wait",
            EventName = "Confirmed",
            CorrelationKey = "key-1",
        }], wakeOnCancel: true, _cancellationToken);
        await store.PublishEventAsync(NewEvent("key-2"), _cancellationToken);
        var secondLease = await LeaseAsync(store, Start.AddHours(1));
        await store.CompleteRunAsync(secondLease, "\"done\"", Start.AddHours(1), _cancellationToken);
        var notifications = await recorder.StopAsync();

        // Assert
        notifications.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheListenerListensAgainAfterItsConnectionBreaks()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        var timeProvider = new ObservableTimeProvider(Start);
        await using var instance = await ListeningInstance.StartAsync(connectionString, timeProvider);
        var terminated = await TerminateListenerAsync(connectionString);
        await timeProvider.WaitForTimerAsync(NpgsqlDueRunListener.ReconnectDelay, _cancellationToken);
        timeProvider.Advance(NpgsqlDueRunListener.ReconnectDelay);
        await instance.WaitUntilListeningAsync();

        // Act
        await instance.Store.CreateRunAsync(NewRun("run-1"), _cancellationToken);

        // Assert
        terminated.ShouldBe(1);
        await Should.NotThrowAsync(instance.WaitForSignalAsync());
    }

    [Fact]
    public async Task AWorkerStartsARunThatAnotherInstanceStartedWithoutWaitingForThePollingInterval()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        var timeProvider = new ObservableTimeProvider(Start);
        var startedRuns = new StartedRuns();
        await using var workerInstance = new ServiceCollection()
            .AddSingleton<TimeProvider>(timeProvider)
            .AddSingleton(startedRuns)
            .AddPostgresStore(connectionString, StorePickup.RowLocking, varig =>
            {
                varig.AddWorkflow<ReportingWorkflow>();
                varig.PollingInterval = PollingInterval;
            })
            .BuildServiceProvider();
        await using var clientInstance = new ServiceCollection()
            .AddSingleton<TimeProvider>(timeProvider)
            .AddPostgresStore(connectionString, StorePickup.RowLocking, varig =>
            {
                varig.AddWorkflow<ReportingWorkflow>();
                varig.WorkerEnabled = false;
            })
            .BuildServiceProvider();
        var worker = workerInstance.GetServices<IHostedService>().Single(service => service.GetType().Name == "WorkflowWorker");
        await worker.StartAsync(_cancellationToken);
        await WaitUntilTheWorkerListensAsync(timeProvider);

        // Act
        await clientInstance
            .GetRequiredService<IWorkflowClient>()
            .StartAsync<ReportingWorkflow>("run-1", "input", _cancellationToken);
        var started = await startedRuns.WaitForNextAsync(_cancellationToken);
        await worker.StopAsync(_cancellationToken);

        // Assert
        started.ShouldBe("run-1");
    }

    private static WorkflowRun NewRun(string id) => new()
    {
        Id = id,
        WorkflowName = "Workflow",
        Input = "{}",
        Status = WorkflowStatus.Pending,
        CreatedAt = Start,
        WakeAt = Start,
    };

    private static WorkflowEvent NewEvent(string correlationKey) => new()
    {
        Id = Guid.NewGuid(),
        EventName = "Confirmed",
        CorrelationKey = correlationKey,
        Payload = "{}",
        PublishedAt = Start.AddSeconds(1),
    };

    private async Task<WorkflowLease> LeaseAsync(IWorkflowStore store, DateTimeOffset now) =>
        (await store.AcquireDueRunsAsync("instance-1", now, LeaseDuration, maxCount: 1, _cancellationToken)).Single().Lease!;

    private async Task<WorkflowLease> LeaseNewRunAsync(ListeningInstance instance, string workflowId)
    {
        await instance.Store.CreateRunAsync(NewRun(workflowId), _cancellationToken);

        // The new run signals too. The test takes that signal, so the next one comes from the write the test acts on.
        await instance.WaitForSignalAsync();
        return await LeaseAsync(instance.Store, Start);
    }

    private async Task<int> TerminateListenerAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(_cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(pg_terminate_backend(pid))::int FROM pg_stat_activity
            WHERE datname = current_database() AND query LIKE 'LISTEN %' AND pid <> pg_backend_pid()
            """,
            connection);
        return (int)(await command.ExecuteScalarAsync(_cancellationToken))!;
    }

    private async Task WaitUntilTheWorkerListensAsync(ObservableTimeProvider timeProvider)
    {
        // The worker finds no run and waits, which starts its listener. The listener signals once when it listens, so
        // the worker looks again, finds no run, and waits a second time.
        await timeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);
        await timeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);
    }
}
