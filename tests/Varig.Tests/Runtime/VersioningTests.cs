using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class VersioningTests
{
    private const string Shipping = "Shipping";
    private static readonly TimeSpan CoolingOff = TimeSpan.FromDays(1);
    private static readonly TimeSpan UnsupportedRunDelay = TimeSpan.FromMinutes(1);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AWorkflowWithoutAVersionStartsItsRunsOnVersion1()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.Client.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Assert
        run.WorkflowVersion.ShouldBe(1);
    }

    [Fact]
    public async Task ANewRunStartsOnTheWorkflowsVersionAndTakesItsPath()
    {
        // Arrange
        await using var host = CreateHost<ShippingWorkflowVersion2>();
        await host.StartAsync<ShippingWorkflowVersion2>("order-1", "input", _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(CoolingOff, _cancellationToken);

        // Assert
        var run = await host.GetRunAsync("order-1", _cancellationToken);
        run.WorkflowVersion.ShouldBe(2);
        (await host.GetResultAsync<string>("order-1", _cancellationToken)).ShouldBe("shipped express");
        host.SideEffects().Calls.ShouldBe(["charge", "ship-express"]);
    }

    [Fact]
    public async Task AParkedRunThatStartedOnAnOlderVersionReplaysItsOldPath()
    {
        // Arrange
        await using var deployments = new Deployments();
        var version1 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion1>(Shipping));
        await version1.StartAsync<ShippingWorkflowVersion1>("order-1");
        var version2 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion2>(Shipping));
        deployments.TimeProvider.Advance(CoolingOff);

        // Act
        await version2.RunUntilIdleAsync();

        // Assert
        var run = await deployments.GetRunAsync("order-1");
        run.Status.ShouldBe(WorkflowStatus.Completed);
        run.WorkflowVersion.ShouldBe(1);
        run.Result.ShouldBe("\"shipped\"");
        deployments.SideEffects.Calls.ShouldBe(["charge", "ship"]);
    }

    [Fact]
    public async Task ARunKeepsItsVersionWhenALaterVersionIsDeployed()
    {
        // Arrange
        await using var deployments = new Deployments();
        var version2 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion2>(Shipping));
        await version2.StartAsync<ShippingWorkflowVersion2>("order-1");
        var version3 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion3>(Shipping));
        deployments.TimeProvider.Advance(CoolingOff);

        // Act
        await version3.RunUntilIdleAsync();

        // Assert
        var run = await deployments.GetRunAsync("order-1");
        run.WorkflowVersion.ShouldBe(2);
        run.Result.ShouldBe("\"shipped express\"");
        deployments.SideEffects.Calls.ShouldBe(["charge", "ship-express"]);
    }

    [Fact]
    public async Task AReplayAfterACrashTakesThePathOfTheRunsVersionAgain()
    {
        // Arrange
        await using var deployments = new Deployments();
        var version1 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion1>(Shipping));
        await version1.StartAsync<ShippingWorkflowVersion1>("order-1");
        var version2 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion2>(Shipping));
        deployments.Store.SimulateCrash("ship", CrashPoint.AfterSave);
        deployments.TimeProvider.Advance(CoolingOff);

        // Act
        await version2.RunUntilIdleAsync();

        // Assert
        var run = await deployments.GetRunAsync("order-1");
        run.Status.ShouldBe(WorkflowStatus.Completed);
        run.Result.ShouldBe("\"shipped\"");
        deployments.SideEffects.Calls.ShouldBe(["charge", "ship"]);
    }

    [Fact]
    public async Task ARunOfANewerVersionWaitsForAnInstanceThatKnowsTheVersion()
    {
        // Arrange
        await using var deployments = new Deployments();
        var version2 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion2>(Shipping));
        var version1 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion1>(Shipping));
        await version2.Client.StartAsync<ShippingWorkflowVersion2>("order-1", "input", _cancellationToken);

        // Act
        await version1.RunUntilIdleAsync();

        // Assert
        var run = await deployments.GetRunAsync("order-1");
        run.Status.ShouldBe(WorkflowStatus.Parked);
        run.WakeAt.ShouldBe(deployments.TimeProvider.GetUtcNow() + UnsupportedRunDelay);
        (await deployments.Store.GetJournalAsync("order-1", _cancellationToken)).ShouldBeEmpty();
        deployments.SideEffects.Calls.ShouldBeEmpty();
        deployments.Logs.Logs.ShouldContain(log => log.Level == LogLevel.Warning && log.EventId.Id == 10);
    }

    [Fact]
    public async Task ACanceledRunOfANewerVersionStillWaitsAMinuteForAnInstanceThatKnowsTheVersion()
    {
        // Arrange
        await using var deployments = new Deployments();
        var version2 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion2>(Shipping));
        var version1 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion1>(Shipping));
        await version2.Client.StartAsync<ShippingWorkflowVersion2>("order-1", "input", _cancellationToken);
        await version1.Client.CancelAsync("order-1", "Out of stock.", _cancellationToken);

        // Act
        await version1.RunUntilIdleAsync();

        // Assert
        var run = await deployments.GetRunAsync("order-1");
        run.Status.ShouldBe(WorkflowStatus.Parked);
        run.WakeAt.ShouldBe(deployments.TimeProvider.GetUtcNow() + UnsupportedRunDelay);
    }

    [Fact]
    public async Task ARunThatWaitedForItsVersionRunsOnAnInstanceThatKnowsIt()
    {
        // Arrange
        await using var deployments = new Deployments();
        var version2 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion2>(Shipping));
        var version1 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion1>(Shipping));
        await version2.Client.StartAsync<ShippingWorkflowVersion2>("order-1", "input", _cancellationToken);
        await version1.RunUntilIdleAsync();
        deployments.TimeProvider.Advance(UnsupportedRunDelay);

        // Act
        await version2.RunUntilIdleAsync();
        deployments.TimeProvider.Advance(CoolingOff);
        await version2.RunUntilIdleAsync();

        // Assert
        (await deployments.GetRunAsync("order-1")).Status.ShouldBe(WorkflowStatus.Completed);
        deployments.SideEffects.Calls.ShouldBe(["charge", "ship-express"]);
    }

    [Fact]
    public async Task ARunBelowTheMinimumVersionWaitsUntilADeploySupportsItsVersionAgain()
    {
        // Arrange
        await using var deployments = new Deployments();
        var version1 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion1>(Shipping));
        await version1.StartAsync<ShippingWorkflowVersion1>("order-1");
        var version3 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion3>(Shipping));
        deployments.TimeProvider.Advance(CoolingOff);

        // Act
        await version3.RunUntilIdleAsync();

        // Assert
        var run = await deployments.GetRunAsync("order-1");
        run.Status.ShouldBe(WorkflowStatus.Parked);
        run.WakeAt.ShouldBe(deployments.TimeProvider.GetUtcNow() + UnsupportedRunDelay);
        deployments.SideEffects.Calls.ShouldBe(["charge"]);
        deployments.Logs.Logs.ShouldContain(log => log.Level == LogLevel.Error && log.EventId.Id == 11);
    }

    [Fact]
    public async Task ARunBelowTheMinimumVersionResumesItsOldPathAfterADeployThatSupportsIt()
    {
        // Arrange
        await using var deployments = new Deployments();
        var version1 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion1>(Shipping));
        await version1.StartAsync<ShippingWorkflowVersion1>("order-1");
        var version3 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion3>(Shipping));
        deployments.TimeProvider.Advance(CoolingOff);
        await version3.RunUntilIdleAsync();
        var version2 = deployments.Deploy(varig => varig.AddWorkflow<ShippingWorkflowVersion2>(Shipping));
        deployments.TimeProvider.Advance(UnsupportedRunDelay);

        // Act
        await version2.RunUntilIdleAsync();

        // Assert
        (await deployments.GetRunAsync("order-1")).Result.ShouldBe("\"shipped\"");
        deployments.SideEffects.Calls.ShouldBe(["charge", "ship"]);
    }

    [Fact]
    public async Task TheTestHostStartsARunOnAnOlderVersionSoATestCanCheckThatPath()
    {
        // Arrange
        await using var host = CreateHost<ShippingWorkflowVersion2>();
        await host.StartOnVersionAsync<ShippingWorkflowVersion2>("order-1", "input", workflowVersion: 1, _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(CoolingOff, _cancellationToken);

        // Assert
        (await host.GetRunAsync("order-1", _cancellationToken)).WorkflowVersion.ShouldBe(1);
        (await host.GetResultAsync<string>("order-1", _cancellationToken)).ShouldBe("shipped");
        host.SideEffects().Calls.ShouldBe(["charge", "ship"]);
    }

    [Fact]
    public async Task TheTestHostRejectsAVersionBelow1()
    {
        // Arrange
        await using var host = CreateHost<ShippingWorkflowVersion2>();

        // Act
        var act = () => host.StartOnVersionAsync<ShippingWorkflowVersion2>("order-1", "input", workflowVersion: 0, _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void AWorkflowVersionBelow1IsRejected()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddVarig(varig => varig.AddWorkflow<VersionZeroWorkflow>());

        // Assert
        act.ShouldThrow<ArgumentException>().Message.ShouldContain("A workflow version is 1 or higher");
    }

    [Fact]
    public void AMinimumVersionBelow1IsRejected()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddVarig(varig => varig.AddWorkflow<MinimumVersionZeroWorkflow>());

        // Assert
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void AMinimumVersionAboveTheWorkflowsVersionIsRejected()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddVarig(varig => varig.AddWorkflow<MinimumAboveVersionWorkflow>());

        // Assert
        act.ShouldThrow<ArgumentException>();
    }

    private static WorkflowTestHost CreateHost<TWorkflow>()
        where TWorkflow : class =>
        WorkflowTestHost.Create(
            varig => varig.AddWorkflow<TWorkflow>(),
            services => services.AddSingleton<SideEffects>());
}
