using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class CompensationRunTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task CompensateAsyncRunsTheUndoActionsNewestFirst()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<TripWorkflow>("trip-1", new TripInput(FailureHandling.Compensate), _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Completed);
        (await host.GetResultAsync<string>("trip-1", _cancellationToken)).ShouldBe("cancelled");
        host.SideEffects().Calls.ShouldBe(
            ["trip-1:book-flight", "trip-1:book-hotel", "trip-1:pay", "trip-1:cancel-hotel", "trip-1:cancel-flight"]);
    }

    [Fact]
    public async Task AnUndoActionGetsTheIdempotencyKeyOfItsOwnName()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<TripWorkflow>("trip-1", new TripInput(FailureHandling.Compensate), _cancellationToken);

        // Assert
        host.SideEffects().Calls.ShouldContain("trip-1:cancel-flight");
    }

    [Fact]
    public async Task TheJournalKeepsEachUndoActionAsAStepUnderItsName()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<TripWorkflow>("trip-1", new TripInput(FailureHandling.Compensate), _cancellationToken);

        // Assert
        var journal = await host.Store.GetJournalAsync("trip-1", _cancellationToken);
        journal.Select(entry => (entry.Name, entry.Kind, entry.Status)).ShouldBe(
            [
                ("book-flight", JournalEntryKind.Step, JournalEntryStatus.Completed),
                ("book-hotel", JournalEntryKind.Step, JournalEntryStatus.Completed),
                ("pay", JournalEntryKind.Step, JournalEntryStatus.Failed),
                ("cancel-hotel", JournalEntryKind.Step, JournalEntryStatus.Completed),
                ("cancel-flight", JournalEntryKind.Step, JournalEntryStatus.Completed),
            ]);
    }

    [Fact]
    public async Task AnExceptionThatLeavesRunAsyncRunsTheUndoActionsNewestFirstAndFailsTheRun()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<TripWorkflow>("trip-1", new TripInput(FailureHandling.Uncaught), _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe("Varig.StepFailedException");
        run.Error.Message.ShouldStartWith("Step 'pay' failed");
        host.SideEffects().Calls.ShouldBe(
            ["trip-1:book-flight", "trip-1:book-hotel", "trip-1:pay", "trip-1:cancel-hotel", "trip-1:cancel-flight"]);
    }

    [Fact]
    public async Task CompensateAsyncRemovesItsUndoActionsSoAFailingRunDoesNotRunThemAgain()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<TripWorkflow>(
            "trip-1",
            new TripInput(FailureHandling.CompensateAndRethrow),
            _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Message.ShouldStartWith("Step 'pay' failed");
        host.SideEffects().Count("trip-1:cancel-hotel").ShouldBe(1);
        host.SideEffects().Count("trip-1:cancel-flight").ShouldBe(1);
    }

    [Fact]
    public async Task AWorkflowThatCatchesTheFailureAndCompletesRunsNoUndoAction()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<TripWorkflow>("trip-1", new TripInput(FailureHandling.Ignore), _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Completed);
        host.SideEffects().Calls.ShouldBe(["trip-1:book-flight", "trip-1:book-hotel", "trip-1:pay"]);
    }

    [Theory]
    [InlineData(FailureHandling.Compensate)]
    [InlineData(FailureHandling.Uncaught)]
    public async Task ACrashAfterAnUndoActionIsSavedDoesNotRunItAgain(FailureHandling handling)
    {
        // Arrange
        await using var host = TestHost.Create();
        host.SimulateCrash("cancel-hotel", CrashPoint.AfterSave);

        // Act
        await host.StartAsync<TripWorkflow>("trip-1", new TripInput(handling), _cancellationToken);

        // Assert
        host.SideEffects().Calls.ShouldBe(
            ["trip-1:book-flight", "trip-1:book-hotel", "trip-1:pay", "trip-1:cancel-hotel", "trip-1:cancel-flight"]);
    }

    [Theory]
    [InlineData(FailureHandling.Compensate)]
    [InlineData(FailureHandling.Uncaught)]
    public async Task ACrashBeforeAnUndoActionIsSavedRunsItAgain(FailureHandling handling)
    {
        // Arrange
        await using var host = TestHost.Create();
        host.SimulateCrash("cancel-hotel", CrashPoint.BeforeSave);

        // Act
        await host.StartAsync<TripWorkflow>("trip-1", new TripInput(handling), _cancellationToken);

        // Assert
        host.SideEffects().Calls.ShouldBe(
            [
                "trip-1:book-flight",
                "trip-1:book-hotel",
                "trip-1:pay",
                "trip-1:cancel-hotel",
                "trip-1:cancel-hotel",
                "trip-1:cancel-flight",
            ]);
    }

    [Fact]
    public async Task AFailingRunResumesItsUndoActionsAfterAnUndoActionWaitsForARetry()
    {
        // Arrange
        await using var host = TestHost.Create();
        var parked = await host.StartAsync<TripWorkflow>(
            "trip-1",
            new TripInput(FailureHandling.Uncaught, HotelCancelFailures: 1),
            _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        parked.Status.ShouldBe(WorkflowStatus.Parked);
        var run = await host.GetRunAsync("trip-1", _cancellationToken);
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Message.ShouldStartWith("Step 'pay' failed");
        host.SideEffects().Count("trip-1:cancel-hotel").ShouldBe(2);
        host.SideEffects().Count("trip-1:cancel-flight").ShouldBe(1);
    }

    [Theory]
    [InlineData(FailureHandling.Compensate)]
    [InlineData(FailureHandling.Uncaught)]
    public async Task AnUndoActionThatFailsForGoodDoesNotStopTheOtherUndoActions(FailureHandling handling)
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TripWorkflow>(
            "trip-1",
            new TripInput(handling, HotelCancelFailures: 2),
            _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        var run = await host.GetRunAsync("trip-1", _cancellationToken);
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe("Varig.CompensationFailedException");
        host.SideEffects().Calls.ShouldBe(
            [
                "trip-1:book-flight",
                "trip-1:book-hotel",
                "trip-1:pay",
                "trip-1:cancel-hotel",
                "trip-1:cancel-hotel",
                "trip-1:cancel-flight",
            ]);
    }

    [Fact]
    public async Task AFailedCompensationNamesTheFailedUndoAction()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TripWorkflow>(
            "trip-1",
            new TripInput(FailureHandling.Compensate, HotelCancelFailures: 2),
            _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        var run = await host.GetRunAsync("trip-1", _cancellationToken);
        run.Error.ShouldNotBeNull().Message.ShouldBe(
            "Compensation did not complete: 1 undo action(s) failed for good. "
            + "Step 'cancel-hotel' failed after 2 attempt(s): System.TimeoutException: Cancel attempt 2 timed out.");
    }

    [Fact]
    public async Task AFailedCompensationOfAFailingRunNamesTheFailedUndoActionAndWhyTheRunFailed()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TripWorkflow>(
            "trip-1",
            new TripInput(FailureHandling.Uncaught, HotelCancelFailures: 2),
            _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        var run = await host.GetRunAsync("trip-1", _cancellationToken);
        run.Error.ShouldNotBeNull().Message.ShouldBe(
            "Compensation did not complete: 1 undo action(s) failed for good. "
            + "Step 'cancel-hotel' failed after 2 attempt(s): System.TimeoutException: Cancel attempt 2 timed out. "
            + "The run failed with Varig.StepFailedException: "
            + "Step 'pay' failed after 1 attempt(s): System.InvalidOperationException: The card was declined.");
    }

    [Fact]
    public async Task AFailureAfterClearRunsNoUndoAction()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<TripWorkflow>(
            "trip-1",
            new TripInput(FailureHandling.Uncaught, BookingIsFinal: true),
            _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        host.SideEffects().Calls.ShouldBe(["trip-1:book-flight", "trip-1:book-hotel", "trip-1:pay"]);
    }

    [Fact]
    public async Task EachCompensationRunsOrClearsOnlyItsOwnUndoActionsAndAFailingRunRunsTheRestNewestFirst()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<SeveralCompensationsWorkflow>("several-1", "input", _cancellationToken);

        // Assert
        host.SideEffects().Calls.ShouldBe(["release-b", "release-c", "release-a"]);
    }

    [Theory]
    [InlineData("undo-after-step", "send")]
    [InlineData("step-after-undo", "unsend")]
    public async Task AnUndoActionAndAnotherOperationCannotShareAName(string input, string name)
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<UndoNameWorkflow>("names-1", input, _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe("System.InvalidOperationException");
        run.Error.Message.ShouldContain($"already has the name '{name}'");
    }

    [Fact]
    public async Task AnUndoActionNameWithAColonFailsTheRunWhenTheWorkflowAddsIt()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<UndoNameWorkflow>("names-1", "colon", _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe("System.ArgumentException");
        run.Error.Message.ShouldContain("contains ':'");
    }
}
