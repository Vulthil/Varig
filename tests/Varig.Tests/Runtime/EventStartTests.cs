using Microsoft.Extensions.DependencyInjection;
using Varig.Shared;
using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class EventStartTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnEventStartsTheRunThatTakesIt()
    {
        // Arrange
        await using var host = CreateHost();

        // Act
        var woken = await host.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);

        // Assert
        woken.ShouldBe(0);
        var run = await host.GetRunAsync("order-1", _cancellationToken);
        run.WorkflowName.ShouldBe(nameof(FulfilmentWorkflow));
        run.Input.ShouldBe("\"order-1\"");
        run.Status.ShouldBe(WorkflowStatus.Parked);
        var taken = (await host.GetJournalAsync("order-1", _cancellationToken)).Single(entry => entry.Name == "event-1");
        taken.Result.ShouldNotBeNull().ShouldContain(nameof(OrderPaid));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EventsThatStartARunCanArriveInAnyOrder(bool paidFirst)
    {
        // Arrange
        await using var host = CreateHost();
        Func<Task>[] deliveries =
        [
            () => host.ReceiveEventAsync(new OrderConfirmed("order-1"), "message-1", _cancellationToken),
            () => host.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-2", _cancellationToken),
        ];

        // Act
        await deliveries[paidFirst ? 1 : 0]();
        await deliveries[paidFirst ? 0 : 1]();

        // Assert
        (await host.GetResultAsync<string>("order-1", _cancellationToken)).ShouldBe("order-1 paid 25 after 2 events");
    }

    [Fact]
    public async Task ASecondDeliveryOfTheEventThatStartedTheRunIsDropped()
    {
        // Arrange
        await using var host = CreateHost();
        await host.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);

        // Act
        await host.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);
        await host.ReceiveEventAsync(new OrderConfirmed("order-1"), "message-2", _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("order-1", _cancellationToken)).ShouldBe("order-1 paid 25 after 2 events");
    }

    [Fact]
    public async Task APublishedEventStartsARunToo()
    {
        // Arrange
        await using var host = CreateHost();

        // Act
        await host.PublishEventAsync("order-1", new OrderPaid("order-1", 25), _cancellationToken);
        await host.PublishEventAsync("order-1", new OrderConfirmed("order-1"), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("order-1", _cancellationToken)).ShouldBe("order-1 paid 25 after 2 events");
    }

    [Fact]
    public async Task TheCorrelationKeyOfAnEventCanBeTheIdAndTheInputOfTheRunItStarts()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig
            .StartOnEvent<OrderPaid, PaymentWorkflow>()
            .AddEvent<OrderPaid>(paid => paid.OrderId)
            .AddWorkflow<PaymentWorkflow>());

        // Act
        await host.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);

        // Assert
        var run = await host.GetRunAsync("order-1", _cancellationToken);
        run.WorkflowName.ShouldBe(nameof(PaymentWorkflow));
        run.Input.ShouldBe("\"order-1\"");
    }

    [Fact]
    public async Task TheCorrelationKeyCanBeTheIdOfARunWhoseInputComesFromTheEvent()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig
            .AddWorkflow<PaymentWorkflow>()
            .AddEvent<OrderPaid>(paid => paid.OrderId)
            .StartOnEvent<OrderPaid, PaymentWorkflow>(paid => $"paid {paid.Amount}"));

        // Act
        await host.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);

        // Assert
        (await host.GetRunAsync("order-1", _cancellationToken)).Input.ShouldBe("\"paid 25\"");
    }

    [Fact]
    public async Task APublishedEventStartsTheRunWithTheKeyItIsPublishedWith()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig
            .AddWorkflow<PaymentWorkflow>()
            .AddEvent<OrderPaid>(paid => paid.OrderId)
            .StartOnEvent<OrderPaid, PaymentWorkflow>());

        // Act
        await host.PublishEventAsync("customer-7", new OrderPaid("order-1", 25), _cancellationToken);

        // Assert
        (await host.GetRunAsync("customer-7", _cancellationToken)).Input.ShouldBe("\"customer-7\"");
        (await host.Client.GetRunAsync("order-1", _cancellationToken)).ShouldBeNull();
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("order:1")]
    public async Task ACorrelationKeyThatIsNoWorkflowIdThrowsArgumentExceptionAndStartsNoRun(string orderId)
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig
            .AddWorkflow<PaymentWorkflow>()
            .AddEvent<OrderPaid>(paid => paid.OrderId)
            .StartOnEvent<OrderPaid, PaymentWorkflow>());

        // Act
        var act = () => host.Client.ReceiveEventAsync(new OrderPaid(orderId, 25), "message-1", _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<ArgumentException>();
        (await host.Client.GetRunAsync(orderId, _cancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task AnEventForAFinishedRunStartsNothing()
    {
        // Arrange
        await using var host = CreateHost();
        await host.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);
        await host.ReceiveEventAsync(new OrderConfirmed("order-1"), "message-2", _cancellationToken);
        var finished = await host.GetRunAsync("order-1", _cancellationToken);

        // Act
        await host.ReceiveEventAsync(new OrderPaid("order-1", 30), "message-3", _cancellationToken);

        // Assert
        finished.Status.ShouldBe(WorkflowStatus.Completed);
        (await host.GetRunAsync("order-1", _cancellationToken)).ShouldBe(finished);
    }

    [Fact]
    public async Task AnEventStartsANewRunAfterTheFinishedOneIsDeleted()
    {
        // Arrange
        await using var host = CreateHost();
        await host.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);
        await host.ReceiveEventAsync(new OrderConfirmed("order-1"), "message-2", _cancellationToken);
        await host.Client.DeleteRunAsync("order-1", _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Act
        await host.ReceiveEventAsync(new OrderPaid("order-1", 30), "message-3", _cancellationToken);

        // Assert
        (await host.GetRunAsync("order-1", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Parked);
    }

    [Fact]
    public async Task OneEventCanStartRunsOfSeveralWorkflows()
    {
        // Arrange
        await using var host = CreateHost(varig => varig
            .StartOnEvent<OrderPaid, PaymentWorkflow>(paid => $"payment-{paid.OrderId}", paid => paid.OrderId));

        // Act
        await host.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);

        // Assert
        (await host.GetRunAsync("order-1", _cancellationToken)).WorkflowName.ShouldBe(nameof(FulfilmentWorkflow));
        (await host.GetRunAsync("payment-order-1", _cancellationToken)).WorkflowName.ShouldBe(nameof(PaymentWorkflow));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("order:1")]
    public async Task AnEventWithoutAValidWorkflowIdThrowsArgumentExceptionAndStartsNoRun(string? workflowId)
    {
        // Arrange
        await using var host = CreateHost(varig => varig
            .StartOnEvent<OrderPaid, PaymentWorkflow>(_ => workflowId!, paid => paid.OrderId));

        // Act
        var act = () => host.Client.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<ArgumentException>();
        (await host.Client.GetRunAsync("order-1", _cancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task AnInputThatCannotBeReadFromTheEventThrowsArgumentExceptionAndStartsNoRun()
    {
        // Arrange
        await using var host = CreateHost(varig => varig
            .StartOnEvent<OrderPaid, PaymentWorkflow>(
                paid => $"payment-{paid.OrderId}",
                _ => throw new FormatException("The amount is wrong.")));

        // Act
        var act = () => host.Client.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);

        // Assert
        var exception = await act.ShouldThrowAsync<ArgumentException>();
        exception.Message.ShouldContain("The workflow input of the 'Varig.Shared.OrderPaid' event could not be read");
        exception.InnerException.ShouldBeOfType<FormatException>();
        (await host.Client.GetRunAsync("order-1", _cancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task AnInputOfAnotherTypeThanTheWorkflowTakesThrowsArgumentException()
    {
        // Arrange
        await using var host = CreateHost(varig => varig
            .StartOnEvent<OrderPaid, PaymentWorkflow>(paid => $"payment-{paid.OrderId}", paid => paid));

        // Act
        var act = () => host.Client.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task AnEventWhoseIdBelongsToAnotherWorkflowThrowsArgumentExceptionAndIsNotStored()
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<PaymentWorkflow>("order-1", "order-1", _cancellationToken);

        // Act
        var act = () => host.Client.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<ArgumentException>()).Message.ShouldContain("is a run of 'PaymentWorkflow'");
        (await host.Store().FindEventAsync("order-1", nameof(OrderPaid), "order-1", _cancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task AnEventThatStartsAnUnregisteredWorkflowThrowsInvalidOperationException()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig
            .AddEvent<OrderPaid>(paid => paid.OrderId)
            .StartOnEvent<OrderPaid, FulfilmentWorkflow>(paid => paid.OrderId, paid => paid.OrderId));

        // Act
        var act = () => host.Client.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<InvalidOperationException>()).Message.ShouldContain("Register it with AddWorkflow");
    }

    [Fact]
    public async Task ANewDeliveryGivesTheRunItsEventWhenTheStoreFailedAfterTheStart()
    {
        // Arrange
        await using var harness = new ExecutionHarness(varig => FulfilmentWorkflow.Register(varig));
        harness.Store.FailPublishes(1);
        var deliver = () => harness.Client.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-1", _cancellationToken);
        await deliver.ShouldThrowAsync<InvalidOperationException>();
        await harness.Engine.ExecuteDueRunsAsync(1, _cancellationToken);

        // Act
        var woken = await deliver();

        // Assert
        woken.ShouldBe(1);
    }

    [Fact]
    public async Task ARunTakesAnEventFromAnInstanceWhoseClockIsBehind()
    {
        // Arrange
        var store = new InMemoryWorkflowStore();
        await using var ahead = CreateHost(store);
        await using var behind = CreateHost(store);
        ahead.TimeProvider.Advance(TimeSpan.FromSeconds(2));
        await ahead.Client.ReceiveEventAsync(new OrderConfirmed("order-1"), "message-1", _cancellationToken);

        // Act
        await behind.Client.ReceiveEventAsync(new OrderPaid("order-1", 25), "message-2", _cancellationToken);
        await ahead.RunUntilIdleAsync(_cancellationToken);

        // Assert
        (await ahead.GetResultAsync<string>("order-1", _cancellationToken)).ShouldBe("order-1 paid 25 after 2 events");
    }

    private static WorkflowTestHost CreateHost() => CreateHost(static _ => { });

    private static WorkflowTestHost CreateHost(Action<VarigBuilder> configureVarig) =>
        WorkflowTestHost.Create(varig => configureVarig(FulfilmentWorkflow.Register(varig).AddWorkflow<PaymentWorkflow>()));

    private static WorkflowTestHost CreateHost(IWorkflowStore store) =>
        WorkflowTestHost.Create(
            varig => FulfilmentWorkflow.Register(varig),
            services => services.AddSingleton(store));
}
