using Varig.Shared;
using Varig.Storage;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class LeaseRenewalTests
{
    private static readonly DateTimeOffset Start = ExecutionHarness.Start;
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan RenewalInterval = TimeSpan.FromMinutes(1);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheEngineRenewsTheLeaseWhileAStepRunsSoNoOtherInstanceTakesTheRunOver()
    {
        // Arrange
        await using var harness = new ExecutionHarness(varig => varig.LeaseDuration = LeaseDuration);
        await harness.StartRunsAsync("run-1");
        var execution = harness.Engine.ExecuteDueRunsAsync(1, _cancellationToken);
        await harness.Gate.WaitForStartAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(RenewalInterval, _cancellationToken);

        // Act
        harness.TimeProvider.Advance(RenewalInterval);
        var renewed = await harness.Store.WaitForRenewalAsync(_cancellationToken);
        var takenOver = await harness.Store.AcquireDueRunsAsync("instance-2", Start + LeaseDuration, LeaseDuration, 1, _cancellationToken);
        harness.Gate.Open();
        await execution.WithinHangGuard();

        // Assert
        renewed!.ExpiresAt.ShouldBe(Start + RenewalInterval + LeaseDuration);
        takenOver.ShouldBeEmpty();
        (await harness.Store.GetRunAsync("run-1", _cancellationToken))!.Status.ShouldBe(WorkflowStatus.Completed);
    }

    [Fact]
    public async Task ARunKeepsItsLeaseWhenARenewalFailsAndTheNextOneSucceedsBeforeTheLeaseExpires()
    {
        // Arrange
        await using var harness = new ExecutionHarness(varig => varig.LeaseDuration = LeaseDuration);
        harness.Store.FailRenewals(1);
        await harness.StartRunsAsync("run-1");
        var execution = harness.Engine.ExecuteDueRunsAsync(1, _cancellationToken);
        await harness.Gate.WaitForStartAsync(_cancellationToken);

        // Act
        await harness.TimeProvider.WaitForTimerAsync(RenewalInterval, _cancellationToken);
        harness.TimeProvider.Advance(RenewalInterval);
        var failed = await harness.Store.WaitForRenewalAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(RenewalInterval, _cancellationToken);
        harness.TimeProvider.Advance(RenewalInterval);
        var renewed = await harness.Store.WaitForRenewalAsync(_cancellationToken);
        harness.Gate.Open();
        await execution.WithinHangGuard();

        // Assert
        failed.ShouldBeNull();
        renewed!.ExpiresAt.ShouldBe(Start + RenewalInterval * 2 + LeaseDuration);
        (await harness.Store.GetRunAsync("run-1", _cancellationToken))!.Status.ShouldBe(WorkflowStatus.Completed);
    }

    [Fact]
    public async Task ACancelThatTheRenewalReadsLetsTheRunningStepFinishAndUndoesItAtTheNextOperation()
    {
        // Arrange
        await using var harness = new ExecutionHarness(varig =>
        {
            varig.LeaseDuration = LeaseDuration;
            varig.AddWorkflow<GatedCompensationWorkflow>();
        });
        await harness.Client.StartAsync<GatedCompensationWorkflow>("run-1", "input", _cancellationToken);
        var execution = harness.Engine.ExecuteDueRunsAsync(1, _cancellationToken);
        await harness.Gate.WaitForStartAsync(_cancellationToken);
        await harness.Client.CancelAsync("run-1", "Stop.", _cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(RenewalInterval, _cancellationToken);

        // Act
        harness.TimeProvider.Advance(RenewalInterval);
        await harness.Store.WaitForRenewalAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(RenewalInterval, _cancellationToken);
        harness.Gate.Open();
        await execution.WithinHangGuard();

        // Assert
        var run = (await harness.Store.GetRunAsync("run-1", _cancellationToken))!;
        run.Status.ShouldBe(WorkflowStatus.Canceled);
        run.Error.ShouldNotBeNull().Message.ShouldBe("Workflow run 'run-1' was canceled: Stop.");
        (await harness.Store.GetJournalAsync("run-1", _cancellationToken))
            .Select(entry => (entry.Name, entry.Status))
            .ShouldBe([("book", JournalEntryStatus.Completed), ("unbook", JournalEntryStatus.Completed)]);
    }

    [Fact]
    public async Task AStepIsCanceledWhenAnotherInstanceTookTheRunOver()
    {
        // Arrange
        await using var harness = new ExecutionHarness(varig => varig.LeaseDuration = LeaseDuration);
        await harness.StartRunsAsync("run-1");
        var execution = harness.Engine.ExecuteDueRunsAsync(1, _cancellationToken);
        await harness.Gate.WaitForStartAsync(_cancellationToken);
        var lease = (await harness.Store.GetRunAsync("run-1", _cancellationToken))!.Lease!;
        await harness.Store.ReleaseLeaseAsync(lease, _cancellationToken);
        await harness.Store.AcquireDueRunsAsync("instance-2", Start, LeaseDuration, 1, _cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(RenewalInterval, _cancellationToken);

        // Act
        harness.TimeProvider.Advance(RenewalInterval);
        var canceled = await harness.Gate.WaitForCancellationAsync(_cancellationToken);
        await execution.WithinHangGuard();

        // Assert
        canceled.ShouldBe("run-1");
        (await harness.Store.GetRunAsync("run-1", _cancellationToken))!.Lease!.Owner.ShouldBe("instance-2");
        (await harness.Store.GetJournalAsync("run-1", _cancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task AStepIsCanceledWhenItsLeaseExpiresBeforeTheEngineCanRenewIt()
    {
        // Arrange
        await using var harness = new ExecutionHarness(varig => varig.LeaseDuration = LeaseDuration);
        harness.Store.FailRenewals(int.MaxValue);
        await harness.StartRunsAsync("run-1");
        var execution = harness.Engine.ExecuteDueRunsAsync(1, _cancellationToken);
        await harness.Gate.WaitForStartAsync(_cancellationToken);

        // Act
        for (var renewal = 0; renewal < 3; renewal++)
        {
            await harness.TimeProvider.WaitForTimerAsync(RenewalInterval, _cancellationToken);
            harness.TimeProvider.Advance(RenewalInterval);
        }

        var canceled = await harness.Gate.WaitForCancellationAsync(_cancellationToken);
        await execution.WithinHangGuard();

        // Assert
        canceled.ShouldBe("run-1");
        (await harness.Store.GetJournalAsync("run-1", _cancellationToken)).ShouldBeEmpty();
        var takenOver = await harness.Store.AcquireDueRunsAsync(
            "instance-2",
            harness.TimeProvider.GetUtcNow(),
            LeaseDuration,
            1,
            _cancellationToken);
        takenOver.ShouldHaveSingleItem().Id.ShouldBe("run-1");
    }
}
