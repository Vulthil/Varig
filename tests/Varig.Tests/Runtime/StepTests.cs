using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class StepTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AWorkflowThatNeverParksCompletesWithItsResult()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Completed);
        (await host.GetResultAsync<OrderResult>("order-1", _cancellationToken)).ShouldBe(new OrderResult("reservation-1"));
    }

    [Fact]
    public async Task AStepGetsTheIdempotencyKeyOfItsRunAndName()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Assert
        host.SideEffects().Calls.ShouldContain("charge order-1:charge");
    }

    [Fact]
    public async Task EveryCompletedOperationIsJournaledUnderItsName()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Assert
        var journal = await host.GetJournalAsync("order-1", _cancellationToken);
        journal.Select(entry => (entry.Name, entry.Status)).ShouldBe(
            [("reserve", JournalEntryStatus.Completed), ("charge", JournalEntryStatus.Completed)]);
    }

    [Fact]
    public async Task AFailedAttemptParksTheRunUntilItsRetryIsDue()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<FlakyWorkflow>(
            "flaky-1",
            new FlakyInput(Failures: 1, CatchFailure: false),
            _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Parked);
        run.WakeAt.ShouldBe(host.TimeProvider.GetUtcNow() + TimeSpan.FromMinutes(1));
        host.SideEffects().Calls.ShouldBe(["attempt 1"]);
    }

    [Fact]
    public async Task AStepThatSucceedsOnARetryCompletesTheRun()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 2, CatchFailure: false), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        (await host.GetResultAsync<int>("flaky-1", _cancellationToken)).ShouldBe(3);
        host.SideEffects().Calls.ShouldBe(["attempt 1", "attempt 2", "attempt 3"]);
    }

    [Fact]
    public async Task AStepWithoutAttemptsLeftThrowsStepFailedExceptionIntoTheWorkflow()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 3, CatchFailure: true), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        (await host.GetResultAsync<int>("flaky-1", _cancellationToken)).ShouldBe(-1);
        var entry = (await host.GetJournalAsync("flaky-1", _cancellationToken)).ShouldHaveSingleItem();
        entry.Status.ShouldBe(JournalEntryStatus.Failed);
        entry.Attempt.ShouldBe(3);
        var error = entry.Error.ShouldNotBeNull();
        (error with { StackTrace = null }).ShouldBe(
            new WorkflowError { Type = "System.TimeoutException", Message = "Attempt 3 timed out." });
        error.StackTrace.ShouldNotBeNull().ShouldContain(nameof(FlakyWorkflow));
    }

    [Fact]
    public async Task AnUncaughtStepFailureFailsTheRun()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 3, CatchFailure: false), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        var run = await host.GetRunAsync("flaky-1", _cancellationToken);
        run.Status.ShouldBe(WorkflowStatus.Failed);
        (run.Error.ShouldNotBeNull() with { StackTrace = null }).ShouldBe(new WorkflowError
        {
            Type = "Varig.StepFailedException",
            Message = "Step 'call' failed after 3 attempt(s): System.TimeoutException: Attempt 3 timed out.",
        });
        run.Error.StackTrace.ShouldNotBeNull().ShouldContain(nameof(FlakyWorkflow));
    }
}
