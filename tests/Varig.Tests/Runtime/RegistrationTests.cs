using Microsoft.Extensions.DependencyInjection;
using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class RegistrationTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AWorkflowIsStoredUnderItsClassNameByDefault()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.Client.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Assert
        run.WorkflowName.ShouldBe("OrderWorkflow");
    }

    [Fact]
    public async Task AWorkflowRegisteredUnderAnotherNameIsStoredAndExecutedUnderThatName()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(
            varig => varig.AddWorkflow<OrderWorkflow>("orders"),
            services => services.AddSingleton<SideEffects>());

        // Act
        var run = await host.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Assert
        run.WorkflowName.ShouldBe("orders");
        (await host.GetResultAsync<OrderResult>("order-1", _cancellationToken)).ShouldBe(new OrderResult("reservation-1"));
    }

    [Fact]
    public async Task StartingAnExistingWorkflowIdReturnsTheExistingRun()
    {
        // Arrange
        await using var host = TestHost.Create();
        var first = await host.Client.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Act
        var second = await host.Client.StartAsync<OrderWorkflow>("order-1", new OrderInput("2"), _cancellationToken);

        // Assert
        second.ShouldBe(first);
    }

    [Fact]
    public async Task StartingWithInputOfAnotherTypeIsRejected()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var act = () => host.Client.StartAsync<OrderWorkflow>("order-1", "not an order", _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task StartingAnUnregisteredWorkflowIsRejected()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig.AddWorkflow<ParallelWorkflow>());

        // Act
        var act = () => host.Client.StartAsync<TrialWorkflow>("trial-1", "customer-1", _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TheRunFactoryBuildsTheRunThatStartAsyncStores()
    {
        // Arrange
        await using var host = TestHost.Create();
        var started = await host.Client.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Act
        var run = host.Services.GetRequiredService<IWorkflowRunFactory>().CreateRun<OrderWorkflow>("order-2", new OrderInput("1"));

        // Assert
        run.ShouldBe(started with { Id = "order-2", TraceParent = run.TraceParent, TraceState = run.TraceState });
    }

    [Fact]
    public async Task TheRunFactoryRejectsInputOfAnotherType()
    {
        // Arrange
        await using var host = TestHost.Create();
        var factory = host.Services.GetRequiredService<IWorkflowRunFactory>();

        // Act
        var act = () => factory.CreateRun<OrderWorkflow>("order-1", "not an order");

        // Assert
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void ATypeThatIsNoWorkflowIsRejected()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddVarig(varig => varig.AddWorkflow<SideEffects>());

        // Assert
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void TwoWorkflowsUnderOneNameAreRejected()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddVarig(varig => varig
            .AddWorkflow<OrderWorkflow>("shared")
            .AddWorkflow<TrialWorkflow>("shared"));

        // Assert
        act.ShouldThrow<InvalidOperationException>();
    }

    [Fact]
    public void AnEventNameThatStartsWithVarigIsRejected()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddVarig(varig => varig.AddEvent<ProvisionConfirmed>("Varig.ChildFinished"));

        // Assert
        act.ShouldThrow<ArgumentException>().ParamName.ShouldBe("name");
    }
}
