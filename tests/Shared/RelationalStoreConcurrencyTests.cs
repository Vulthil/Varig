using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Varig.EntityFrameworkCore;
using Varig.Storage;

namespace Varig.Shared;

public abstract class RelationalStoreConcurrencyTests
{
    protected const int RunCount = 40;
    private const int BurstSize = 60;
    protected static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    protected static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);
    private static readonly DateTimeOffset PublishedAt = Start.AddSeconds(1);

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
                    () => store.ParkRunAsync(lease, wakeAt: null, [NewWait(correlationKey)], wakeOnCancel: true, CancellationToken),
                    CancellationToken),
                Task.Run(() => store.PublishEventAsync(NewEvent(correlationKey), CancellationToken), CancellationToken));
            wakeTimes.Add((await store.GetRunAsync($"run-{index}", CancellationToken))!.WakeAt);
        }

        // Assert
        wakeTimes.ShouldAllBe(wakeAt => wakeAt == PublishedAt);
    }

    [Fact]
    public async Task ManyEventsThatArriveAtTheSameTimeAreAllStored()
    {
        // Arrange
        await using var services = CreateServices(await CreateDatabaseAsync(), StorePickup.RowLocking);
        var store = services.GetRequiredService<IWorkflowStore>();
        await store.CreateRunAsync(NewRun("run-1"), CancellationToken);
        var events = Enumerable.Range(0, BurstSize).Select(index => NewEvent($"key-{index}")).ToList();

        // Act
        await AtTheSameTimeAsync(events, workflowEvent => store.PublishEventAsync(workflowEvent, CancellationToken));

        // Assert
        foreach (var workflowEvent in events)
        {
            (await store.FindEventAsync("run-1", "Confirmed", workflowEvent.CorrelationKey, CancellationToken)).ShouldBe(workflowEvent);
        }
    }

    [Fact]
    public async Task AnEventThatArrivesManyTimesAtTheSameTimeWakesTheRunOnce()
    {
        // Arrange
        await using var services = CreateServices(await CreateDatabaseAsync(), StorePickup.RowLocking);
        var store = services.GetRequiredService<IWorkflowStore>();
        await store.CreateRunAsync(NewRun("run-1"), CancellationToken);
        var lease = (await LeaseAsync(store, 1)).Single();
        await store.ParkRunAsync(lease, wakeAt: null, [NewWait("key-1")], wakeOnCancel: true, CancellationToken);
        var workflowEvent = NewEvent("key-1");
        var woken = 0;

        // Act
        await AtTheSameTimeAsync(
            Enumerable.Repeat(workflowEvent, BurstSize),
            async repeated => Interlocked.Add(ref woken, await store.PublishEventAsync(repeated, CancellationToken)));

        // Assert
        woken.ShouldBe(1);
    }

    [Fact]
    public async Task ManyRunsThatParkOnManyInstancesWhileTheirEventsArriveAllWake()
    {
        // Arrange
        const int instanceCount = 10;
        var connectionString = await CreateDatabaseAsync();
        var instances = Enumerable.Range(0, instanceCount)
            .Select(_ => CreateServices(connectionString, StorePickup.RowLocking))
            .ToList();
        var stores = instances.ConvertAll(instance => instance.GetRequiredService<IWorkflowStore>());
        await CreateRunsAsync(stores[0], parentId: null);
        var leases = await LeaseAsync(stores[0], BurstSize);

        // Act
        await AtTheSameTimeAsync(
            leases.SelectMany((lease, index) => new Func<Task>[]
            {
                () => stores[index % instanceCount]
                    .ParkRunAsync(lease, wakeAt: null, [NewWait(lease.WorkflowId)], wakeOnCancel: true, CancellationToken),
                () => stores[(index + 1) % instanceCount].PublishEventAsync(NewEvent(lease.WorkflowId), CancellationToken),
            }),
            call => call());

        // Assert
        foreach (var lease in leases)
        {
            (await stores[0].GetRunAsync(lease.WorkflowId, CancellationToken))!.WakeAt.ShouldBe(PublishedAt);
        }

        foreach (var instance in instances)
        {
            await instance.DisposeAsync();
        }
    }

    [Fact]
    public async Task ManyChildrenThatFinishAtTheSameTimeAllReachTheirParent()
    {
        // Arrange
        await using var services = CreateServices(await CreateDatabaseAsync(), StorePickup.RowLocking);
        var store = services.GetRequiredService<IWorkflowStore>();
        await store.CreateRunAsync(NewRun("parent"), CancellationToken);
        await LeaseAsync(store, 1);
        await CreateRunsAsync(store, "parent");
        var leases = await LeaseAsync(store, BurstSize);

        // Act
        await AtTheSameTimeAsync(leases, lease => store.CompleteRunAsync(lease, "1", PublishedAt, CancellationToken));

        // Assert
        foreach (var lease in leases)
        {
            var finished = await store.FindEventAsync(
                "parent",
                WorkflowEvent.ChildFinishedEventName,
                lease.WorkflowId,
                CancellationToken);
            finished.ShouldNotBeNull().PublishedAt.ShouldBe(PublishedAt);
        }
    }

    [Fact]
    public async Task APublishDoesNotWaitForAnOpenTransactionThatAddedARun()
    {
        // Arrange
        await using var services = CreateInstance(
            await CreateDatabaseAsync(),
            StorePickup.RowLocking,
            new StepCounter(),
            new FakeTimeProvider(Start));
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(CancellationToken);
        services.GetRequiredService<IDbContextWorkflowStarter>().AddRun<CountingWorkflow>(context, "run-1", "input");
        await context.SaveChangesAsync(CancellationToken);

        // Act
        await services.GetRequiredService<IWorkflowStore>()
            .PublishEventAsync(NewEvent("key-1"), CancellationToken)
            .WithinHangGuard();
        await transaction.CommitAsync(CancellationToken);

        // Assert
        var found = await services.GetRequiredService<IWorkflowStore>()
            .FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken);
        found.ShouldNotBeNull();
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

    private static EventWait NewWait(string correlationKey) => new()
    {
        Name = "wait",
        EventName = "Confirmed",
        CorrelationKey = correlationKey,
    };

    private static WorkflowEvent NewEvent(string correlationKey) => new()
    {
        Id = Guid.CreateVersion7(),
        EventName = "Confirmed",
        CorrelationKey = correlationKey,
        Payload = "{}",
        PublishedAt = PublishedAt,
    };

    private Task AtTheSameTimeAsync<T>(IEnumerable<T> items, Func<T, Task> call) =>
        Task.WhenAll(items.Select(item => Task.Run(() => call(item), CancellationToken)));

    private async Task CreateRunsAsync(IWorkflowStore store, string? parentId)
    {
        for (var index = 0; index < BurstSize; index++)
        {
            await store.CreateRunAsync(NewRun($"run-{index}") with { ParentWorkflowId = parentId }, CancellationToken);
        }
    }

    private async Task<List<WorkflowLease>> LeaseAsync(IWorkflowStore store, int count)
    {
        var runs = await store.AcquireDueRunsAsync("instance-1", Start, LeaseDuration, count, CancellationToken);
        runs.Count.ShouldBe(count);
        return [.. runs.Select(run => run.Lease!)];
    }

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
