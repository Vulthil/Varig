using Microsoft.Extensions.DependencyInjection;
using Varig.Runtime;
using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class ChildWorkflowTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AParentGetsTheResultOfTheChildItRuns()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<SingleChildWorkflow>("parent-1", new ChildRequest("router"), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("parent-1", _cancellationToken)).ShouldBe("provisioned router");
        host.SideEffects().Calls.ShouldBe(["provision parent-1:child:provision"]);
    }

    [Fact]
    public async Task AChildRunTakesItsIdFromTheParentAndTheChildName()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<SingleChildWorkflow>("parent-1", new ChildRequest("router"), _cancellationToken);

        // Assert
        var child = await host.GetRunAsync("parent-1:child", _cancellationToken);
        child.ParentWorkflowId.ShouldBe("parent-1");
        child.WorkflowName.ShouldBe(nameof(ProvisionChildWorkflow));
        child.Status.ShouldBe(WorkflowStatus.Completed);
    }

    [Fact]
    public async Task AParentParksWithoutAWakeTimeUntilItsChildFinishes()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var parent = await host.StartAsync<SingleChildWorkflow>(
            "parent-1",
            new ChildRequest("router", WaitsForConfirmation: true),
            _cancellationToken);

        // Assert
        parent.Status.ShouldBe(WorkflowStatus.Parked);
        parent.WakeAt.ShouldBeNull();
    }

    [Fact]
    public async Task AChildThatFinishesWakesItsWaitingParent()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<SingleChildWorkflow>(
            "parent-1",
            new ChildRequest("router", WaitsForConfirmation: true),
            _cancellationToken);

        // Act
        await host.PublishEventAsync("router", new ProvisionConfirmed("active"), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("parent-1", _cancellationToken)).ShouldBe("provisioned router");
    }

    [Fact]
    public async Task AFailedChildThrowsChildWorkflowFailedExceptionInItsParent()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<SingleChildWorkflow>("parent-1", new ChildRequest("router", Fails: true), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("parent-1", _cancellationToken))
            .ShouldBe($"caught parent-1:child: {typeof(StepFailedException).FullName}");
    }

    [Fact]
    public async Task ChildrenStartedBeforeTheFirstWaitRunAtTheSameTime()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<TwoChildrenWorkflow>(
            "parent-1",
            new TwoChildrenInput(ChildrenWaitForConfirmation: true, DelayBeforeWait: TimeSpan.Zero),
            _cancellationToken);

        // Assert
        (await host.GetRunAsync("parent-1:first", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Parked);
        (await host.GetRunAsync("parent-1:second", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Parked);
    }

    [Fact]
    public async Task AChildThatFinishesBeforeItsParentWaitsForItIsNotLost()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TwoChildrenWorkflow>(
            "parent-1",
            new TwoChildrenInput(ChildrenWaitForConfirmation: true, DelayBeforeWait: TimeSpan.Zero),
            _cancellationToken);
        await host.PublishEventAsync("second", new ProvisionConfirmed("active"), _cancellationToken);

        // Act
        await host.PublishEventAsync("first", new ProvisionConfirmed("active"), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("parent-1", _cancellationToken)).ShouldBe("provisioned first + provisioned second");
    }

    [Fact]
    public async Task ChildrenThatFinishWhileTheirParentSleepsAreFoundByTheLaterWaits()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TwoChildrenWorkflow>(
            "parent-1",
            new TwoChildrenInput(ChildrenWaitForConfirmation: false, DelayBeforeWait: TimeSpan.FromMinutes(10)),
            _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(10), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("parent-1", _cancellationToken)).ShouldBe("provisioned first + provisioned second");
    }

    [Theory]
    [InlineData(CrashPoint.BeforeSave)]
    [InlineData(CrashPoint.AfterSave)]
    public async Task ACrashWhenTheChildStartIsJournaledStartsNoSecondChild(CrashPoint point)
    {
        // Arrange
        await using var host = TestHost.Create();
        host.SimulateCrash("child", point);

        // Act
        await host.StartAsync<SingleChildWorkflow>("parent-1", new ChildRequest("router"), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("parent-1", _cancellationToken)).ShouldBe("provisioned router");
        host.SideEffects().Calls.ShouldBe(["provision parent-1:child:provision"]);
    }

    [Theory]
    [InlineData(CrashPoint.BeforeSave)]
    [InlineData(CrashPoint.AfterSave)]
    public async Task ACrashWhenTheChildResultIsJournaledStillGivesTheParentTheResult(CrashPoint point)
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<SingleChildWorkflow>(
            "parent-1",
            new ChildRequest("router", WaitsForConfirmation: true),
            _cancellationToken);
        host.SimulateCrash("child", point);

        // Act
        await host.PublishEventAsync("router", new ProvisionConfirmed("active"), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("parent-1", _cancellationToken)).ShouldBe("provisioned router");
        host.SideEffects().Calls.ShouldBe(["provision parent-1:child:provision"]);
    }

    [Theory]
    [InlineData(CrashPoint.BeforeSave)]
    [InlineData(CrashPoint.AfterSave)]
    public async Task ACrashWhenTheChildFailureIsJournaledStillThrowsInTheParent(CrashPoint point)
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<SingleChildWorkflow>(
            "parent-1",
            new ChildRequest("router", Fails: true, WaitsForConfirmation: true),
            _cancellationToken);
        host.SimulateCrash("child", point);

        // Act
        await host.PublishEventAsync("router", new ProvisionConfirmed("active"), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("parent-1", _cancellationToken))
            .ShouldBe($"caught parent-1:child: {typeof(StepFailedException).FullName}");
    }

    [Fact]
    public async Task AStoredRunWithTheChildIdThatIsNotThisRunsChildFailsTheParent()
    {
        // Arrange
        await using var host = TestHost.Create();
        var stranger = host.Services.GetRequiredService<IWorkflowRunFactory>()
            .CreateRun<ProvisionChildWorkflow>("stranger-1", new ChildRequest("other")) with { Id = "parent-1:child" };
        await host.Services.GetRequiredService<IWorkflowStore>().CreateRunAsync(stranger, _cancellationToken);

        // Act
        var parent = await host.StartAsync<SingleChildWorkflow>("parent-1", new ChildRequest("router"), _cancellationToken);

        // Assert
        parent.Status.ShouldBe(WorkflowStatus.Failed);
        parent.Error.ShouldNotBeNull().Message.ShouldContain("is not the child 'child' of this run");
    }

    [Fact]
    public async Task AChildWithAnotherResultTypeFailsTheParent()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var parent = await host.StartAsync<WrongChildResultWorkflow>("parent-1", new ChildRequest("router"), _cancellationToken);

        // Assert
        parent.Status.ShouldBe(WorkflowStatus.Failed);
        parent.Error.ShouldNotBeNull().Message.ShouldBe(
            $"The result of '{nameof(ProvisionChildWorkflow)}' is 'System.String', not 'System.Int32'.");
    }

    [Fact]
    public async Task AnotherOperationCannotTakeTheNameOfAStartedChild()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var parent = await host.StartAsync<ChildNameClashWorkflow>("parent-1", new ChildRequest("router"), _cancellationToken);

        // Assert
        parent.Status.ShouldBe(WorkflowStatus.Failed);
        parent.Error.ShouldNotBeNull().Message.ShouldBe(WorkflowContext.NameInUse("child").Message);
    }

    [Fact]
    public void TheChildWorkflowIdNeverChangesBetweenVersionsOfVarig()
    {
        // Act
        var childWorkflowId = WorkflowContext.GetChildWorkflowId("order-42", "provision");

        // Assert
        childWorkflowId.ShouldBe("order-42:provision");
    }

    [Fact]
    public void TheEventNameOfAFinishedChildNeverChangesBetweenVersionsOfVarig()
    {
        // Act
        var finished = WorkflowEvent.ForFinishedChild("order-42:provision", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        // Assert
        finished.EventName.ShouldBe("Varig.ChildFinished");
        finished.CorrelationKey.ShouldBe("order-42:provision");
    }
}
