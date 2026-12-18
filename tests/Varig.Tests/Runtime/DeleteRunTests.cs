using Varig.Storage;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class DeleteRunTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeletingAFinishedRunLetsItsIdStartANewRun()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TripWorkflow>("trip-1", new TripInput(FailureHandling.Compensate), _cancellationToken);

        // Act
        var deleted = await host.Client.DeleteRunAsync("trip-1", _cancellationToken);
        var gone = await host.Client.GetRunAsync("trip-1", _cancellationToken);
        var restarted = await host.StartAsync<TripWorkflow>("trip-1", new TripInput(FailureHandling.Compensate), _cancellationToken);

        // Assert
        deleted.ShouldBeTrue();
        gone.ShouldBeNull();
        restarted.Status.ShouldBe(WorkflowStatus.Completed);
        host.SideEffects().Count("trip-1:book-flight").ShouldBe(2);
    }

    [Fact]
    public async Task DeletingAnUnknownRunReturnsFalse()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var deleted = await host.Client.DeleteRunAsync("trip-1", _cancellationToken);

        // Assert
        deleted.ShouldBeFalse();
    }

    [Fact]
    public async Task DeletingAParkedRunThrowsAndKeepsTheRun()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<BookingWorkflow>("trip-1", new BookingInput("payment-1"), _cancellationToken);

        // Act
        var delete = () => host.Client.DeleteRunAsync("trip-1", _cancellationToken);

        // Assert
        var exception = await delete.ShouldThrowAsync<InvalidOperationException>();
        exception.Message.ShouldBe(
            "Workflow run 'trip-1' is Parked, not finished, so it cannot be deleted. Cancel it, and delete it after it ends.");
        (await host.GetRunAsync("trip-1", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Parked);
    }

    [Fact]
    public async Task DeletingAParentDeletesItsChildren()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<SingleChildWorkflow>("parent-1", new ChildRequest("router"), _cancellationToken);

        // Act
        await host.Client.DeleteRunAsync("parent-1", _cancellationToken);

        // Assert
        (await host.Client.GetRunAsync("parent-1", _cancellationToken)).ShouldBeNull();
        (await host.Client.GetRunAsync("parent-1:child", _cancellationToken)).ShouldBeNull();
        (await host.Store.GetJournalAsync("parent-1:child", _cancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task DeletingAFinishedChildOfAParentThatStillRunsThrowsSoTheParentGetsItsResult()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TwoChildrenWorkflow>(
            "parent-1",
            new TwoChildrenInput(ChildrenWaitForConfirmation: false, DelayBeforeWait: TimeSpan.FromMinutes(5)),
            _cancellationToken);

        // Act
        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => host.Client.DeleteRunAsync("parent-1:first", _cancellationToken));
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(5), _cancellationToken);

        // Assert
        exception.Message.ShouldContain("its parent run 'parent-1' is unfinished");
        (await host.GetResultAsync<string>("parent-1", _cancellationToken)).ShouldBe("provisioned first + provisioned second");
    }
}
