using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Varig.Runtime;
using Varig.Shared;
using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class WorkerTests
{
    private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(1);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheWorkerExecutesTheRunsThatAreDueWhenItStarts()
    {
        // Arrange
        await using var harness = new ExecutionHarness();
        harness.Gate.Open(3);
        await harness.StartRunsAsync("run-1", "run-2", "run-3");

        // Act
        await harness.Worker.StartAsync(_cancellationToken);
        string[] completed =
        [
            await harness.Store.WaitForCompletionAsync(_cancellationToken),
            await harness.Store.WaitForCompletionAsync(_cancellationToken),
            await harness.Store.WaitForCompletionAsync(_cancellationToken),
        ];
        await harness.Worker.StopAsync(_cancellationToken);

        // Assert
        completed.ShouldBe(["run-1", "run-2", "run-3"], ignoreOrder: true);
    }

    [Fact]
    public async Task TheWorkerLooksForDueRunsAgainAfterThePollingInterval()
    {
        // Arrange
        await using var harness = new ExecutionHarness();
        harness.Gate.Open();
        await harness.Worker.StartAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);
        await harness.StartRunsAsync("run-1");
        var leaseBeforeTheInterval = (await harness.Store.GetRunAsync("run-1", _cancellationToken))!.Lease;

        // Act
        harness.TimeProvider.Advance(PollingInterval);
        var completed = await harness.Store.WaitForCompletionAsync(_cancellationToken);
        await harness.Worker.StopAsync(_cancellationToken);

        // Assert
        leaseBeforeTheInterval.ShouldBeNull();
        completed.ShouldBe("run-1");
    }

    [Fact]
    public async Task TheWorkerLooksForDueRunsAtOnceWhenTheDueRunSignalFires()
    {
        // Arrange
        var signal = new ManualDueRunSignal();
        await using var harness = new ExecutionHarness(dueRunSignal: signal);
        harness.Gate.Open();
        await harness.Worker.StartAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);
        await harness.StartRunsAsync("run-1");

        // Act
        signal.Fire();
        var completed = await harness.Store.WaitForCompletionAsync(_cancellationToken);
        await harness.Worker.StopAsync(_cancellationToken);

        // Assert
        completed.ShouldBe("run-1");
        harness.Store.Acquisitions.ShouldBe(2);
    }

    [Fact]
    public async Task TheWorkerStillLooksForDueRunsAfterThePollingIntervalWhenTheDueRunSignalStaysQuiet()
    {
        // Arrange
        await using var harness = new ExecutionHarness(dueRunSignal: new ManualDueRunSignal());
        harness.Gate.Open();
        await harness.Worker.StartAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);
        await harness.StartRunsAsync("run-1");

        // Act
        harness.TimeProvider.Advance(PollingInterval);
        var completed = await harness.Store.WaitForCompletionAsync(_cancellationToken);
        await harness.Worker.StopAsync(_cancellationToken);

        // Assert
        completed.ShouldBe("run-1");
    }

    [Fact]
    public async Task TheWorkerFallsBackToThePollingIntervalWhenTheDueRunSignalFails()
    {
        // Arrange
        await using var harness = new ExecutionHarness(dueRunSignal: new FailingDueRunSignal());
        harness.Gate.Open();
        await harness.Worker.StartAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);
        await harness.StartRunsAsync("run-1");

        // Act
        harness.TimeProvider.Advance(PollingInterval);
        var completed = await harness.Store.WaitForCompletionAsync(_cancellationToken);
        await harness.Worker.StopAsync(_cancellationToken);

        // Assert
        completed.ShouldBe("run-1");
        harness.Store.Acquisitions.ShouldBe(2);
    }

    [Fact]
    public async Task TheWorkerLeasesNoMoreRunsThanItCanExecuteAtOnce()
    {
        // Arrange
        await using var harness = new ExecutionHarness(varig => varig.MaxConcurrentRuns = 2);
        string[] workflowIds = ["run-1", "run-2", "run-3"];
        await harness.StartRunsAsync(workflowIds);
        await harness.Worker.StartAsync(_cancellationToken);
        string[] firstStarted =
        [
            await harness.Gate.WaitForStartAsync(_cancellationToken),
            await harness.Gate.WaitForStartAsync(_cancellationToken),
        ];
        var waiting = workflowIds.Except(firstStarted).Single();
        var leaseWhileTwoRun = (await harness.Store.GetRunAsync(waiting, _cancellationToken))!.Lease;

        // Act
        harness.Gate.Open();
        var thirdStarted = await harness.Gate.WaitForStartAsync(_cancellationToken);
        harness.Gate.Open(2);
        for (var completion = 0; completion < workflowIds.Length; completion++)
        {
            await harness.Store.WaitForCompletionAsync(_cancellationToken);
        }

        await harness.Worker.StopAsync(_cancellationToken);

        // Assert
        leaseWhileTwoRun.ShouldBeNull();
        thirdStarted.ShouldBe(waiting);
    }

    [Fact]
    public async Task TheWorkerTriesAgainAfterThePollingIntervalWhenThePickupFails()
    {
        // Arrange
        await using var harness = new ExecutionHarness();
        harness.Gate.Open();
        await harness.StartRunsAsync("run-1");
        harness.Store.FailAcquisitions(1);
        await harness.Worker.StartAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);

        // Act
        harness.TimeProvider.Advance(PollingInterval);
        var completed = await harness.Store.WaitForCompletionAsync(_cancellationToken);
        await harness.Worker.StopAsync(_cancellationToken);

        // Assert
        completed.ShouldBe("run-1");
        harness.Store.Acquisitions.ShouldBe(2);
    }

    [Fact]
    public async Task StoppingTheWorkerCancelsARunningStepAndReleasesTheLease()
    {
        // Arrange
        await using var harness = new ExecutionHarness();
        await harness.StartRunsAsync("run-1");
        await harness.Worker.StartAsync(_cancellationToken);
        await harness.Gate.WaitForStartAsync(_cancellationToken);

        // Act
        await harness.Worker.StopAsync(_cancellationToken);

        // Assert
        (await harness.Gate.WaitForCancellationAsync(_cancellationToken)).ShouldBe("run-1");
        var run = (await harness.Store.GetRunAsync("run-1", _cancellationToken))!;
        run.Status.ShouldBe(WorkflowStatus.Pending);
        run.Lease.ShouldBeNull();
        (await harness.Store.GetJournalAsync("run-1", _cancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task AWorkerThatIsTurnedOffLeasesNoRuns()
    {
        // Arrange
        await using var harness = new ExecutionHarness(varig => varig.WorkerEnabled = false);
        await harness.StartRunsAsync("run-1");

        // Act
        await harness.Worker.StartAsync(_cancellationToken);
        await harness.Worker.ExecuteTask!.WithinHangGuard();

        // Assert
        harness.Store.Acquisitions.ShouldBe(0);
    }

    [Fact]
    public async Task AddVarigRegistersOneWorkerOneRelayAndOneRetentionWhenItIsCalledTwice()
    {
        // Arrange
        var services = new ServiceCollection()
            .AddSingleton<IWorkflowStore>(new InMemoryWorkflowStore())
            .AddSingleton<StepGate>()
            .AddSingleton<SideEffects>();

        // Act
        services
            .AddVarig(varig => varig.AddWorkflow<GatedWorkflow>())
            .AddVarig(varig => varig.AddWorkflow<OrderWorkflow>());

        // Assert
        await using var provider = services.BuildServiceProvider();
        provider.GetServices<IHostedService>().Select(service => service.GetType()).ShouldBe(
            [typeof(WorkflowWorker), typeof(MessageRelay), typeof(RunRetention)]);
    }
}
