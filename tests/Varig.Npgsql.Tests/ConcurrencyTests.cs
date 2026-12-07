using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Varig.Npgsql.Tests.Fixtures;
using Varig.Storage;

namespace Varig.Npgsql.Tests;

public sealed class ConcurrencyTests(PostgresServer server)
{
    private const int RunCount = 40;
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(StorePickup.EntityFrameworkCore)]
    [InlineData(StorePickup.SkipLocked)]
    public async Task EveryDueRunIsLeasedToExactlyOneOfManyInstances(StorePickup pickup)
    {
        // Arrange
        await using var services = StoreServices.Create(await server.CreateDatabaseAsync(), pickup);
        var store = services.GetRequiredService<IWorkflowStore>();
        for (var index = 0; index < RunCount; index++)
        {
            await store.CreateRunAsync(NewRun($"run-{index}"), _cancellationToken);
        }

        var leased = new ConcurrentBag<string>();

        // Act
        await Task.WhenAll(Enumerable.Range(1, 4).Select(instance =>
            Task.Run(() => LeaseUntilAllAreLeasedAsync(store, $"instance-{instance}", leased), _cancellationToken)));

        // Assert
        leased.Count.ShouldBe(RunCount);
        leased.Distinct().Count().ShouldBe(RunCount);
    }

    [Fact]
    public async Task APickupSkipsARunThatAnotherTransactionLocks()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        await using var services = StoreServices.Create(connectionString, StorePickup.SkipLocked);
        var store = services.GetRequiredService<IWorkflowStore>();
        await store.CreateRunAsync(NewRun("run-locked") with { WakeAt = Start.AddSeconds(-1) }, _cancellationToken);
        await store.CreateRunAsync(NewRun("run-free"), _cancellationToken);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(_cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(_cancellationToken);
        await using var lockCommand = new NpgsqlCommand(
            """SELECT 1 FROM varig_workflow_runs WHERE "Id" = 'run-locked' FOR UPDATE""",
            connection,
            transaction);
        await lockCommand.ExecuteNonQueryAsync(_cancellationToken);

        // Act
        var leased = await store
            .AcquireDueRunsAsync("instance-1", Start, LeaseDuration, maxCount: 10, _cancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), _cancellationToken);

        // Assert
        leased.ShouldHaveSingleItem().Id.ShouldBe("run-free");
    }

    [Theory]
    [InlineData(StorePickup.EntityFrameworkCore)]
    [InlineData(StorePickup.SkipLocked)]
    public async Task AParkAndAPublishThatRaceNeverMissEachOther(StorePickup pickup)
    {
        // Arrange
        await using var services = StoreServices.Create(await server.CreateDatabaseAsync(), pickup);
        var store = services.GetRequiredService<IWorkflowStore>();
        var publishedAt = Start.AddSeconds(1);
        var wakeTimes = new List<DateTimeOffset?>();

        // Act
        for (var index = 0; index < RunCount; index++)
        {
            var correlationKey = $"key-{index}";
            await store.CreateRunAsync(NewRun($"run-{index}"), _cancellationToken);
            var lease = (await store.AcquireDueRunsAsync("instance-1", Start, LeaseDuration, maxCount: 1, _cancellationToken))
                .Single().Lease!;
            await Task.WhenAll(
                Task.Run(
                    () => store.ParkRunAsync(lease, wakeAt: null, [new EventWait("wait", "Confirmed", correlationKey)], _cancellationToken),
                    _cancellationToken),
                Task.Run(
                    () => store.PublishEventAsync(new WorkflowEvent(Guid.NewGuid(), "Confirmed", correlationKey, "{}", publishedAt), _cancellationToken),
                    _cancellationToken));
            wakeTimes.Add((await store.GetRunAsync($"run-{index}", _cancellationToken))!.WakeAt);
        }

        // Assert
        wakeTimes.ShouldAllBe(wakeAt => wakeAt == publishedAt);
    }

    [Theory]
    [InlineData(StorePickup.EntityFrameworkCore)]
    [InlineData(StorePickup.SkipLocked)]
    public async Task EnginesThatShareADatabaseRunEveryStepOfEveryRunOnce(StorePickup pickup)
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        var counter = new StepCounter();
        var timeProvider = new FakeTimeProvider(Start);
        await using var first = CreateInstance(connectionString, pickup, counter, timeProvider);
        await using var second = CreateInstance(connectionString, pickup, counter, timeProvider);
        await using var third = CreateInstance(connectionString, pickup, counter, timeProvider);
        var client = first.GetRequiredService<IWorkflowClient>();
        for (var index = 0; index < RunCount; index++)
        {
            await client.StartAsync<CountingWorkflow>($"run-{index}", $"input-{index}", _cancellationToken);
        }

        // Act
        await Task.WhenAll(new[] { first, second, third }.Select(instance =>
            Task.Run(() => ExecuteUntilNoneAreDueAsync(instance.GetRequiredService<WorkflowEngine>()), _cancellationToken)));

        // Assert
        for (var index = 0; index < RunCount; index++)
        {
            (await client.GetRunAsync($"run-{index}", _cancellationToken))!.Status.ShouldBe(WorkflowStatus.Completed);
        }

        counter.Runs.Count.ShouldBe(RunCount * 2);
        counter.Runs.Values.ShouldAllBe(count => count == 1);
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

    private static ServiceProvider CreateInstance(
        string connectionString,
        StorePickup pickup,
        StepCounter counter,
        FakeTimeProvider timeProvider) =>
        new ServiceCollection()
            .AddSingleton<TimeProvider>(timeProvider)
            .AddSingleton(counter)
            .AddPostgresStore(connectionString, pickup, varig => varig.AddWorkflow<CountingWorkflow>())
            .BuildServiceProvider();

    private async Task LeaseUntilAllAreLeasedAsync(IWorkflowStore store, string owner, ConcurrentBag<string> leased)
    {
        for (var attempt = 0; attempt < 100 && leased.Count < RunCount; attempt++)
        {
            var runs = await store.AcquireDueRunsAsync(owner, Start, LeaseDuration, maxCount: 3, _cancellationToken);
            foreach (var run in runs)
            {
                leased.Add(run.Id);
            }
        }
    }

    private async Task ExecuteUntilNoneAreDueAsync(WorkflowEngine engine)
    {
        int executed;
        do
        {
            executed = await engine.ExecuteDueRunsAsync(maxCount: 5, _cancellationToken);
        }
        while (executed > 0);
    }
}
