using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Varig.Storage;

namespace Varig.Shared;

public abstract class RelationalStoreConcurrencyTests
{
    protected const int RunCount = 40;
    protected static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    protected static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);

    protected CancellationToken CancellationToken { get; } = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(StorePickup.EntityFrameworkCore)]
    [InlineData(StorePickup.RowLocking)]
    public async Task EveryDueRunIsLeasedToExactlyOneOfManyInstances(StorePickup pickup)
    {
        // Arrange
        await using var services = CreateServices(await CreateDatabaseAsync(), pickup);
        var store = services.GetRequiredService<IWorkflowStore>();
        for (var index = 0; index < RunCount; index++)
        {
            await store.CreateRunAsync(NewRun($"run-{index}"), CancellationToken);
        }

        var leased = new ConcurrentBag<string>();

        // Act
        await Task.WhenAll(Enumerable.Range(1, 4).Select(instance =>
            Task.Run(() => LeaseUntilAllAreLeasedAsync(store, $"instance-{instance}", leased), CancellationToken)));

        // Assert
        leased.Count.ShouldBe(RunCount);
        leased.Distinct().Count().ShouldBe(RunCount);
    }

    [Theory]
    [InlineData(StorePickup.EntityFrameworkCore)]
    [InlineData(StorePickup.RowLocking)]
    public async Task AParkAndAPublishThatRaceNeverMissEachOther(StorePickup pickup)
    {
        // Arrange
        await using var services = CreateServices(await CreateDatabaseAsync(), pickup);
        var store = services.GetRequiredService<IWorkflowStore>();
        var publishedAt = Start.AddSeconds(1);
        var wakeTimes = new List<DateTimeOffset?>();

        // Act
        for (var index = 0; index < RunCount; index++)
        {
            var correlationKey = $"key-{index}";
            await store.CreateRunAsync(NewRun($"run-{index}"), CancellationToken);
            var lease = (await store.AcquireDueRunsAsync("instance-1", Start, LeaseDuration, maxCount: 1, CancellationToken))
                .Single().Lease!;
            await Task.WhenAll(
                Task.Run(
                    () => store.ParkRunAsync(lease, wakeAt: null, [new EventWait
                    {
                        Name = "wait",
                        EventName = "Confirmed",
                        CorrelationKey = correlationKey,
                    }], wakeOnCancel: true, CancellationToken),
                    CancellationToken),
                Task.Run(
                    () => store.PublishEventAsync(new WorkflowEvent
                    {
                        Id = Guid.NewGuid(),
                        EventName = "Confirmed",
                        CorrelationKey = correlationKey,
                        Payload = "{}",
                        PublishedAt = publishedAt,
                    }, CancellationToken),
                    CancellationToken));
            wakeTimes.Add((await store.GetRunAsync($"run-{index}", CancellationToken))!.WakeAt);
        }

        // Assert
        wakeTimes.ShouldAllBe(wakeAt => wakeAt == publishedAt);
    }

    [Theory]
    [InlineData(StorePickup.EntityFrameworkCore)]
    [InlineData(StorePickup.RowLocking)]
    public async Task EnginesThatShareADatabaseRunEveryStepOfEveryRunOnce(StorePickup pickup)
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync();
        var counter = new StepCounter();
        var timeProvider = new FakeTimeProvider(Start);
        await using var first = CreateInstance(connectionString, pickup, counter, timeProvider);
        await using var second = CreateInstance(connectionString, pickup, counter, timeProvider);
        await using var third = CreateInstance(connectionString, pickup, counter, timeProvider);
        var client = first.GetRequiredService<IWorkflowClient>();
        for (var index = 0; index < RunCount; index++)
        {
            await client.StartAsync<CountingWorkflow>($"run-{index}", $"input-{index}", CancellationToken);
        }

        // Act
        await Task.WhenAll(new[] { first, second, third }.Select(instance =>
            Task.Run(() => ExecuteUntilNoneAreDueAsync(instance.GetRequiredService<WorkflowEngine>()), CancellationToken)));

        // Assert
        for (var index = 0; index < RunCount; index++)
        {
            (await client.GetRunAsync($"run-{index}", CancellationToken))!.Status.ShouldBe(WorkflowStatus.Completed);
        }

        counter.Runs.Count.ShouldBe(RunCount * 2);
        counter.Runs.Values.ShouldAllBe(count => count == 1);
    }

    protected static WorkflowRun NewRun(string id) => new()
    {
        Id = id,
        WorkflowName = "Workflow",
        Input = "{}",
        Status = WorkflowStatus.Pending,
        CreatedAt = Start,
        WakeAt = Start,
    };

    protected abstract Task<string> CreateDatabaseAsync();

    protected abstract IServiceCollection AddStore(
        IServiceCollection services,
        string connectionString,
        StorePickup pickup,
        Action<VarigBuilder>? configureVarig);

    protected ServiceProvider CreateServices(string connectionString, StorePickup pickup) =>
        AddStore(new ServiceCollection(), connectionString, pickup, configureVarig: null).BuildServiceProvider();

    private ServiceProvider CreateInstance(
        string connectionString,
        StorePickup pickup,
        StepCounter counter,
        FakeTimeProvider timeProvider) =>
        AddStore(
                new ServiceCollection().AddSingleton<TimeProvider>(timeProvider).AddSingleton(counter),
                connectionString,
                pickup,
                varig => varig.AddWorkflow<CountingWorkflow>())
            .BuildServiceProvider();

    private async Task LeaseUntilAllAreLeasedAsync(IWorkflowStore store, string owner, ConcurrentBag<string> leased)
    {
        for (var attempt = 0; attempt < 100 && leased.Count < RunCount; attempt++)
        {
            var runs = await store.AcquireDueRunsAsync(owner, Start, LeaseDuration, maxCount: 3, CancellationToken);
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
            executed = await engine.ExecuteDueRunsAsync(maxCount: 5, CancellationToken);
        }
        while (executed > 0);
    }
}
