using System.Diagnostics;
using RabbitMQ.Client;
using Varig.RabbitMq.Tests.Fixtures;
using Varig.Shared;

namespace Varig.RabbitMq.Tests;

public sealed class TracingTests(RabbitMqServer server)
{
    private const string Payment = """{"orderId":"order-1","amount":12.5}""";
    private const string ErrorType = "error.type";

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AMessageCarriesTheTraceOfTheSpanThatSentIt()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        var shipments = await broker.BindQueueAsync("ShipOrder");
        await using var instance = RabbitMqInstance.Create(connectionString);
        await Orders.PayAsync(instance, "order-1");

        // Act
        await instance.Engine.SendDueMessagesAsync(10, _cancellationToken);

        // Assert
        var shipment = await shipments.ReadOneAsync();
        shipment.TraceParent.ShouldBe(spans.Single("send ShipOrder").Id);
    }

    [Fact]
    public async Task AnEventContinuesTheTraceOfItsMessageAndTheRunThatTakesItLinksToIt()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString);
        await instance.StartConsumerAsync();
        await Orders.StartAsync(instance, "order-1");
        var sender = ActivitySpanId.CreateRandom();

        // Act
        await broker.PublishAsync("PaymentReceived", Payment, traceParent: $"00-{spans.Root.TraceId}-{sender}-01");
        var receive = await spans.WaitForAsync("receive PaymentReceived");
        await instance.RunUntilIdleAsync("order-1");

        // Assert
        receive.Kind.ShouldBe(ActivityKind.Consumer);
        receive.ParentSpanId.ShouldBe(sender);
        receive.Status.ShouldBe(ActivityStatusCode.Unset);
        receive.GetTagItem("varig.event.name").ShouldBe("PaymentReceived");
        receive.GetTagItem("varig.message.id").ShouldBe("message-1");
        var execution = spans.Named("execute OrderWorkflow")[^1];
        execution.Links.ShouldHaveSingleItem().Context.SpanId.ShouldBe(receive.SpanId);
    }

    [Fact]
    public async Task WhileRabbitMqClientTracesADeliveryTheReceiveSpanIsAChildOfTheDelivery()
    {
        // Arrange
        using var spans = new ActivityRecorder(RabbitMQActivitySource.SubscriberSourceName);
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString);
        await instance.StartConsumerAsync();

        // Act
        await broker.PublishAsync("PaymentReceived", Payment, traceParent: spans.Root.Id);

        // Assert
        var receive = await spans.WaitForAsync("receive PaymentReceived");
        receive.Parent.ShouldNotBeNull().Source.Name.ShouldBe(RabbitMQActivitySource.SubscriberSourceName);
        receive.Parent.ParentSpanId.ShouldBe(spans.Root.SpanId);
    }

    [Theory]
    [InlineData("not json", "System.Text.Json.JsonException")]
    [InlineData("""{"amount":12.5}""", "System.ArgumentException")]
    public async Task AMessageThatIsNotAnEventIsAnErrorInItsTrace(string body, string errorType)
    {
        // Arrange
        using var spans = new ActivityRecorder();
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString);
        await instance.StartConsumerAsync();

        // Act
        await broker.PublishAsync("PaymentReceived", body, traceParent: spans.Root.Id);

        // Assert
        var receive = await spans.WaitForAsync("receive PaymentReceived");
        receive.Status.ShouldBe(ActivityStatusCode.Error);
        receive.GetTagItem(ErrorType).ShouldBe(errorType);
    }

    [Fact]
    public async Task AMessageFromAnExchangeOfNoReceivedEventIsAnErrorInItsTrace()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString);
        await instance.StartConsumerAsync();
        await broker.BindAsync(RabbitMqInstance.QueueName, "Unrelated");

        // Act
        await broker.PublishAsync("Unrelated", Payment, traceParent: spans.Root.Id);

        // Assert
        var receive = await spans.WaitForAsync("receive Unrelated");
        receive.Status.ShouldBe(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task AnEventThatCouldNotBeStoredIsAnErrorInTheTraceOfItsFirstDelivery()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        var timeProvider = new ObservableTimeProvider(DateTimeOffset.UnixEpoch);
        await using var instance = RabbitMqInstance.Create(connectionString, timeProvider: timeProvider);
        await instance.StartConsumerAsync();
        instance.Client.FailNextReceives(1);
        await broker.PublishAsync("PaymentReceived", Payment, traceParent: spans.Root.Id);
        await timeProvider.WaitForTimerAsync(TimeSpan.FromSeconds(1), _cancellationToken);

        // Act
        timeProvider.Advance(TimeSpan.FromSeconds(1));

        // Assert
        var failed = await spans.WaitForAsync("receive PaymentReceived");
        var stored = await spans.WaitForAsync("receive PaymentReceived");
        failed.Status.ShouldBe(ActivityStatusCode.Error);
        failed.GetTagItem(ErrorType).ShouldBe("System.InvalidOperationException");
        stored.Status.ShouldBe(ActivityStatusCode.Unset);
    }
}
