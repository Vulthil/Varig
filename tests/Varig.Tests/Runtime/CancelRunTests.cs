using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class CancelRunTests
{
    private const string Reason = "The customer changed plans.";

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task CancelingAParkedRunRunsItsUndoActionsNewestFirstAndEndsTheRunAsCanceled()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<BookingWorkflow>("trip-1", new BookingInput("payment-1"), _cancellationToken);

        // Act
        var canceled = await host.CancelAsync("trip-1", Reason, _cancellationToken);

        // Assert
        canceled.ShouldBeTrue();
        var run = await host.GetRunAsync("trip-1", _cancellationToken);
        run.Status.ShouldBe(WorkflowStatus.Canceled);
        run.FinishedAt.ShouldBe(host.TimeProvider.GetUtcNow());
        (run.Error.ShouldNotBeNull() with { StackTrace = null }).ShouldBe(new WorkflowError
        {
            Type = "Varig.WorkflowCanceledException",
            Message = $"Workflow run 'trip-1' was canceled: {Reason}",
        });
        host.SideEffects().Calls.ShouldBe(
            ["trip-1:book-flight", "trip-1:book-hotel", "trip-1:cancel-hotel", "trip-1:cancel-flight"]);
    }

    [Fact]
    public async Task CancelAsyncReturnsFalseForAnUnknownRun()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var canceled = await host.CancelAsync("trip-1", Reason, _cancellationToken);

        // Assert
        canceled.ShouldBeFalse();
    }

    [Fact]
    public async Task CancelAsyncReturnsFalseForAFinishedRunAndLeavesItCompleted()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<BookingWorkflow>("trip-1", new BookingInput("payment-1"), _cancellationToken);
        await host.PublishEventAsync("payment-1", new ProvisionConfirmed("paid"), _cancellationToken);

        // Act
        var canceled = await host.CancelAsync("trip-1", Reason, _cancellationToken);

        // Assert
        canceled.ShouldBeFalse();
        (await host.GetResultAsync<string>("trip-1", _cancellationToken)).ShouldBe("booked");
        host.SideEffects().Calls.ShouldNotContain("trip-1:cancel-flight");
    }

    [Fact]
    public async Task AWorkflowThatCatchesTheCancelRunsItsCleanupStepsAndCompletes()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<BookingWorkflow>("trip-1", new BookingInput("payment-1", CatchesCancel: true), _cancellationToken);

        // Act
        await host.CancelAsync("trip-1", Reason, _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("trip-1", _cancellationToken)).ShouldBe($"canceled: {Reason}");
        host.SideEffects().Calls.ShouldBe(
            [
                "trip-1:book-flight",
                "trip-1:book-hotel",
                "trip-1:cancel-hotel",
                "trip-1:cancel-flight",
                "trip-1:notify-customer",
            ]);
    }

    [Fact]
    public async Task ARunCanceledBeforeItsFirstExecutionRunsNoStep()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.Client.StartAsync<BookingWorkflow>("trip-1", new BookingInput("payment-1"), _cancellationToken);

        // Act
        await host.CancelAsync("trip-1", reason: null, _cancellationToken);

        // Assert
        var run = await host.GetRunAsync("trip-1", _cancellationToken);
        run.Status.ShouldBe(WorkflowStatus.Canceled);
        run.Error.ShouldNotBeNull().Message.ShouldBe("Workflow run 'trip-1' was canceled.");
        host.SideEffects().Calls.ShouldBeEmpty();
        (await host.GetJournalAsync("trip-1", _cancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ACrashAfterAnUndoActionOfACanceledRunIsSavedDoesNotRunItAgain()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<BookingWorkflow>("trip-1", new BookingInput("payment-1"), _cancellationToken);
        host.SimulateCrash("cancel-hotel", CrashPoint.AfterSave);

        // Act
        await host.CancelAsync("trip-1", Reason, _cancellationToken);

        // Assert
        (await host.GetRunAsync("trip-1", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Canceled);
        host.SideEffects().Count("trip-1:cancel-hotel").ShouldBe(1);
        host.SideEffects().Count("trip-1:cancel-flight").ShouldBe(1);
    }

    [Fact]
    public async Task AnUndoActionThatWaitsForARetryKeepsTheCanceledRunParkedUntilTheRetryIsDue()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<BookingWorkflow>("trip-1", new BookingInput("payment-1", HotelCancelFailures: 1), _cancellationToken);
        await host.CancelAsync("trip-1", Reason, _cancellationToken);
        var waiting = await host.GetRunAsync("trip-1", _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        waiting.Status.ShouldBe(WorkflowStatus.Parked);
        waiting.WakeAt.ShouldBe(host.TimeProvider.GetUtcNow());
        (await host.GetRunAsync("trip-1", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Canceled);
        host.SideEffects().Count("trip-1:cancel-hotel").ShouldBe(2);
        host.SideEffects().Count("trip-1:cancel-flight").ShouldBe(1);
    }

    [Fact]
    public async Task ACanceledRunWhoseUndoActionFailsForGoodFailsWithACompensationFailedException()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<BookingWorkflow>("trip-1", new BookingInput("payment-1", HotelCancelFailures: 2), _cancellationToken);
        await host.CancelAsync("trip-1", Reason, _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        var run = await host.GetRunAsync("trip-1", _cancellationToken);
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe("Varig.CompensationFailedException");
        run.Error.Message.ShouldContain(Reason);
        host.SideEffects().Count("trip-1:cancel-flight").ShouldBe(1);
    }

    [Fact]
    public async Task ACancelOfARunThatUndoesAfterAFailureWaitsForTheUndoRetryAndTheRunFails()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TripWorkflow>("trip-1", new TripInput(FailureHandling.Uncaught, HotelCancelFailures: 1), _cancellationToken);
        await host.CancelAsync("trip-1", Reason, _cancellationToken);
        var waiting = await host.GetRunAsync("trip-1", _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        waiting.Status.ShouldBe(WorkflowStatus.Parked);
        waiting.WakeAt.ShouldBe(host.TimeProvider.GetUtcNow());
        var run = await host.GetRunAsync("trip-1", _cancellationToken);
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Message.ShouldStartWith("Step 'pay' failed");
        host.SideEffects().Count("trip-1:cancel-hotel").ShouldBe(2);
        host.SideEffects().Count("trip-1:cancel-flight").ShouldBe(1);
    }

    [Fact]
    public async Task ACancelRequestedWhileTheRunExecutesStopsTheRunAfterItParks()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<SelfCancelingWorkflow>("run-1", "Requested from a step.", _cancellationToken);

        // Assert
        var run = await host.GetRunAsync("run-1", _cancellationToken);
        run.Status.ShouldBe(WorkflowStatus.Canceled);
        run.Error.ShouldNotBeNull().Message.ShouldBe("Workflow run 'run-1' was canceled: Requested from a step.");
    }

    [Fact]
    public async Task CancelingAParentCancelsItsChildThatWaitsWithTheParentsReason()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<SingleChildWorkflow>("parent-1", new ChildRequest("router", WaitsForConfirmation: true), _cancellationToken);

        // Act
        await host.CancelAsync("parent-1", Reason, _cancellationToken);

        // Assert
        (await host.GetRunAsync("parent-1", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Canceled);
        var child = await host.GetRunAsync("parent-1:child", _cancellationToken);
        child.Status.ShouldBe(WorkflowStatus.Canceled);
        child.Error.ShouldNotBeNull().Message.ShouldBe($"Workflow run 'parent-1:child' was canceled: {Reason}");
        host.SideEffects().Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task AParentThatWaitsForACanceledChildGetsAChildWorkflowFailedException()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<SingleChildWorkflow>("parent-1", new ChildRequest("router", WaitsForConfirmation: true), _cancellationToken);

        // Act
        await host.CancelAsync("parent-1:child", Reason, _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("parent-1", _cancellationToken))
            .ShouldBe("caught parent-1:child: Varig.WorkflowCanceledException");
        (await host.GetRunAsync("parent-1:child", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Canceled);
    }

    [Fact]
    public async Task TheCancelComesAtTheWaitForAChildWhoseStartTheJournalHolds()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<ChildWaitCatchWorkflow>("parent-1", "router", _cancellationToken);

        // Act
        await host.CancelAsync("parent-1", Reason, _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("parent-1", _cancellationToken)).ShouldBe("canceled while waiting");
        (await host.GetRunAsync("parent-1:child", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Canceled);
    }

    [Fact]
    public async Task AWorkflowThatCaughtTheCancelWaitsOutItsTimerInFull()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<CleanupChildWorkflow>("run-1", "router", _cancellationToken);

        // Act
        await host.CancelAsync("run-1", Reason, _cancellationToken);

        // Assert
        var run = await host.GetRunAsync("run-1", _cancellationToken);
        run.Status.ShouldBe(WorkflowStatus.Parked);
        run.WakeAt.ShouldBe(host.TimeProvider.GetUtcNow().AddMinutes(5));
    }

    [Fact]
    public async Task AChildThatAWorkflowStartsAfterItCaughtTheCancelRunsToItsEnd()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<CleanupChildWorkflow>("run-1", "router", _cancellationToken);
        await host.CancelAsync("run-1", Reason, _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(5), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("run-1", _cancellationToken)).ShouldBe("provisioned router");
        var child = await host.GetRunAsync("run-1:cleanup", _cancellationToken);
        child.Status.ShouldBe(WorkflowStatus.Completed);
        child.CancelRequestedAt.ShouldBeNull();
    }
}
