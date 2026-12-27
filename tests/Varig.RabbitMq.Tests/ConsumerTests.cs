using Varig.RabbitMq.Tests.Fixtures;
using Varig.Shared;

namespace Varig.RabbitMq.Tests;

public sealed class ConsumerTests(RabbitMqServer server)
{
    private const string Payment = """{"orderId":"order-1","amount":12.5}""";

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnEventFromTheQueueWakesTheRunThatWaitsForIt()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString);
        await instance.StartConsumerAsync();
        await Orders.StartAsync(instance, "order-1");

        // Act
        await broker.PublishAsync("PaymentReceived", Payment);
        await instance.Client.ReadReceivedAsync();

        // Assert
        var run = await instance.RunUntilIdleAsync("order-1");
        run.Status.ShouldBe(WorkflowStatus.Completed);
        run.Result.ShouldBe("12.5");
    }

    [Fact]
    public async Task AnEventFromTheQueueStartsTheRunThatTakesIt()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString, configureVarig: StartOrdersOnPayment);
        await instance.StartConsumerAsync();

        // Act
        await broker.PublishAsync("PaymentReceived", Payment);
        await instance.Client.ReadReceivedAsync();

        // Assert
        var run = await instance.RunUntilIdleAsync("order-1");
        run.Status.ShouldBe(WorkflowStatus.Completed);
        run.Result.ShouldBe("12.5");
    }

    [Fact]
    public async Task AnEventThatCannotStartItsRunMovesToTheErrorQueue()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString, configureVarig: StartOrdersOnPayment);
        await instance.StartConsumerAsync();
        var errors = await broker.ConsumeAsync("orders.error");
        const string body = """{"orderId":"order:1","amount":12.5}""";

        // Act
        await broker.PublishAsync("PaymentReceived", body);

        // Assert
        var error = await errors.ReadOneAsync();
        error.Body.ShouldBe(body);
    }

    [Fact]
    public async Task AnEventKeepsTheMessageIdOfItsDelivery()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString);
        await instance.StartConsumerAsync();

        // Act
        await broker.PublishAsync("PaymentReceived", Payment, messageId: "payment-7");

        // Assert
        var received = await instance.Client.ReadReceivedAsync();
        received.MessageId.ShouldBe("payment-7");
    }

    [Fact]
    public async Task AnEventArrivesFromTheExchangeOfItsRegisteredName()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(
            connectionString,
            configureVarig: varig => varig.AddEvent<PaymentReceived>("Payments.Received", payment => payment.OrderId));
        await instance.StartConsumerAsync();

        // Act
        await broker.PublishAsync("Payments.Received", Payment);

        // Assert
        var received = await instance.Client.ReadReceivedAsync();
        received.Event.ShouldBe(new PaymentReceived("order-1", 12.5m));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"amount":12.5}""")]
    public async Task AMessageThatIsNotAnEventMovesToTheErrorQueue(string body)
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString);
        await instance.StartConsumerAsync();
        var errors = await broker.ConsumeAsync("orders.error");

        // Act
        await broker.PublishAsync("PaymentReceived", body);

        // Assert
        var error = await errors.ReadOneAsync();
        error.Body.ShouldBe(body);
        instance.Client.HasReceived().ShouldBeFalse();
    }

    [Fact]
    public async Task AMessageFromAnExchangeOfNoReceivedEventMovesToTheErrorQueue()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString);
        await instance.StartConsumerAsync();
        await broker.BindAsync(RabbitMqInstance.QueueName, "Unrelated");
        var errors = await broker.ConsumeAsync("orders.error");

        // Act
        await broker.PublishAsync("Unrelated", Payment);

        // Assert
        var error = await errors.ReadOneAsync();
        error.Body.ShouldBe(Payment);
        instance.Client.HasReceived().ShouldBeFalse();
    }

    [Fact]
    public async Task AnEventThatCouldNotBeStoredReturnsToTheQueueAfterTheRetryDelay()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        var timeProvider = new ObservableTimeProvider(DateTimeOffset.UnixEpoch);
        await using var instance = RabbitMqInstance.Create(connectionString, timeProvider: timeProvider);
        await instance.StartConsumerAsync();
        instance.Client.FailNextReceives(1);
        await broker.PublishAsync("PaymentReceived", Payment);
        await timeProvider.WaitForTimerAsync(TimeSpan.FromSeconds(1), _cancellationToken);

        // Act
        timeProvider.Advance(TimeSpan.FromSeconds(1));

        // Assert
        var received = await instance.Client.ReadReceivedAsync();
        received.Event.ShouldBe(new PaymentReceived("order-1", 12.5m));
    }

    [Fact]
    public async Task TheRetryDelayDoublesWithEachDeliveryOfTheSameMessage()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        var timeProvider = new ObservableTimeProvider(DateTimeOffset.UnixEpoch);
        await using var instance = RabbitMqInstance.Create(connectionString, timeProvider: timeProvider);
        await instance.StartConsumerAsync();
        instance.Client.FailNextReceives(2);
        await broker.PublishAsync("PaymentReceived", Payment);
        await timeProvider.WaitForTimerAsync(TimeSpan.FromSeconds(1), _cancellationToken);
        timeProvider.Advance(TimeSpan.FromSeconds(1));

        // Act
        await timeProvider.WaitForTimerAsync(TimeSpan.FromSeconds(2), _cancellationToken);
        timeProvider.Advance(TimeSpan.FromSeconds(2));

        // Assert
        var received = await instance.Client.ReadReceivedAsync();
        received.Event.ShouldBe(new PaymentReceived("order-1", 12.5m));
    }

    [Fact]
    public async Task TheConsumerStartsWhenTheBrokerBecomesReachable()
    {
        // Arrange
        var virtualHost = server.NewVirtualHostName();
        var connectionString = server.GetConnectionString(virtualHost);
        var timeProvider = new ObservableTimeProvider(DateTimeOffset.UnixEpoch);
        await using var instance = RabbitMqInstance.Create(connectionString, timeProvider: timeProvider);
        await instance.Consumer.StartAsync(_cancellationToken);
        await timeProvider.WaitForTimerAsync(TimeSpan.FromSeconds(1), _cancellationToken);
        await server.CreateVirtualHostAsync(virtualHost);
        await using var broker = await Broker.ConnectAsync(connectionString);

        // Act
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await instance.Consumer.ExecuteTask!.WithinHangGuard();

        // Assert
        await broker.PublishAsync("PaymentReceived", Payment);
        var received = await instance.Client.ReadReceivedAsync();
        received.Event.ShouldBe(new PaymentReceived("order-1", 12.5m));
    }

    [Fact]
    public async Task AnInstanceWithTheWorkerOffDeclaresNoQueue()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(
            connectionString,
            configureVarig: varig =>
            {
                RabbitMqInstance.AddOrders(varig);
                varig.WorkerEnabled = false;
            });

        // Act
        await instance.StartConsumerAsync();

        // Assert
        (await broker.QueueExistsAsync(RabbitMqInstance.QueueName)).ShouldBeFalse();
    }

    [Fact]
    public async Task AnInstanceStopsWhileAnotherDeliveryWaitsForTheHandler()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var stopping = RabbitMqInstance.Create(connectionString);
        await stopping.StartConsumerAsync();
        stopping.Client.HoldReceives();
        await broker.PublishAsync("PaymentReceived", Payment, messageId: "payment-1");
        await broker.PublishAsync("PaymentReceived", Payment, messageId: "payment-2");
        await stopping.Client.ReadAttemptAsync();

        // Act
        var stop = stopping.Consumer.StopAsync(_cancellationToken);
        stopping.Client.ReleaseReceives();
        await stop.WithinHangGuard();

        // Assert
        await using var running = RabbitMqInstance.Create(connectionString);
        await running.StartConsumerAsync();
        var received = await running.Client.ReadReceivedAsync();
        received.MessageId.ShouldBe("payment-2");
    }

    [Fact]
    public async Task AnEventThatIsInHandlingWhenTheInstanceStopsReturnsToTheQueue()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var stopping = RabbitMqInstance.Create(connectionString);
        await stopping.StartConsumerAsync();
        stopping.Client.BlockReceives();
        await broker.PublishAsync("PaymentReceived", Payment);
        await stopping.Client.ReadAttemptAsync();

        // Act
        await stopping.Consumer.StopAsync(_cancellationToken).WithinHangGuard();

        // Assert
        await using var running = RabbitMqInstance.Create(connectionString);
        await running.StartConsumerAsync();
        var received = await running.Client.ReadReceivedAsync();
        received.Event.ShouldBe(new PaymentReceived("order-1", 12.5m));
    }

    private static void StartOrdersOnPayment(VarigBuilder varig)
    {
        RabbitMqInstance.AddOrders(varig);
        varig.StartOnEvent<PaymentReceived, OrderWorkflow>(payment => payment.OrderId, payment => payment.OrderId);
    }
}
