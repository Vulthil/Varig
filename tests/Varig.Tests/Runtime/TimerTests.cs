using Varig.Storage;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class TimerTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ASleepParksTheRunUntilTheTimerIsDue()
    {
        // Arrange
        await using var host = TestHost.Create();
        var startedAt = host.TimeProvider.GetUtcNow();

        // Act
        var run = await host.StartAsync<TrialWorkflow>("trial-1", "customer-1", _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Parked);
        run.WakeAt.ShouldBe(startedAt + TimeSpan.FromDays(14));
        host.SideEffects().Calls.ShouldBe(["provision"]);
    }

    [Fact]
    public async Task ARunStaysParkedBeforeTheTimerIsDue()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TrialWorkflow>("trial-1", "customer-1", _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromDays(14) - TimeSpan.FromSeconds(1), _cancellationToken);

        // Assert
        (await host.GetRunAsync("trial-1", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Parked);
        host.SideEffects().Calls.ShouldBe(["provision"]);
    }

    [Fact]
    public async Task ACatchAllInTheWorkflowCannotSwallowAPark()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<CatchAllWorkflow>("catch-all-1", "input", _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Parked);
    }

    [Fact]
    public async Task ADueTimerResumesTheRunWithoutRepeatingCompletedSteps()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TrialWorkflow>("trial-1", "customer-1", _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromDays(14), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("trial-1", _cancellationToken)).ShouldBe("done");
        host.SideEffects().Calls.ShouldBe(["provision", "trial-ending-email"]);
    }
}
