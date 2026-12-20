using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using Varig.RabbitMq.Tests.Fixtures;

namespace Varig.RabbitMq.Tests;

public sealed class TransportTests(RabbitMqServer server)
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ASentMessageReachesTheQueuesBoundToTheExchangeOfItsName()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        var shipments = await broker.BindQueueAsync("ShipOrder");
        await using var instance = RabbitMqInstance.Create(connectionString);
        await Orders.PayAsync(instance, "order-1");

        // Act
        await instance.Engine.SendDueMessagesAsync(10, _cancellationToken);

        // Assert
        var shipment = await shipments.ReadOneAsync();
        shipment.ShouldBe(new DeliveredMessage(
            "ShipOrder",
            """{"orderId":"order-1"}""",
            "order-1:ship",
            "ShipOrder",
            "application/json",
            Persistent: true,
            WorkflowId: "order-1"));
    }

    [Fact]
    public async Task AMessageThatNoQueueReceivesStaysInTheOutboxUntilAQueueIsBound()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        await using var instance = RabbitMqInstance.Create(connectionString);
        await Orders.PayAsync(instance, "order-1");
        await instance.Engine.SendDueMessagesAsync(10, _cancellationToken);
        var shipments = await broker.BindQueueAsync("ShipOrder");
        instance.TimeProvider.Advance(TimeSpan.FromSeconds(1));

        // Act
        await instance.Engine.SendDueMessagesAsync(10, _cancellationToken);

        // Assert
        var shipment = await shipments.ReadOneAsync();
        shipment.MessageId.ShouldBe("order-1:ship");
    }

    [Fact]
    public async Task AnExchangeThatWasDeletedIsDeclaredAgainOnTheNextSend()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        var shipments = await broker.BindQueueAsync("ShipOrder");
        await using var instance = RabbitMqInstance.Create(connectionString);
        await Orders.PayAsync(instance, "order-1");
        await instance.Engine.SendDueMessagesAsync(10, _cancellationToken);
        await shipments.ReadOneAsync();
        await broker.DeleteExchangeAsync("ShipOrder");
        await Orders.PayAsync(instance, "order-2");
        await instance.Engine.SendDueMessagesAsync(10, _cancellationToken);
        instance.TimeProvider.Advance(TimeSpan.FromSeconds(1));

        // Act
        await instance.Engine.SendDueMessagesAsync(10, _cancellationToken);

        // Assert
        (await broker.ExchangeExistsAsync("ShipOrder")).ShouldBeTrue();
    }

    [Fact]
    public async Task WithoutAConnectionStringTheRegisteredConnectionCarriesTheMessages()
    {
        // Arrange
        var connectionString = await server.CreateVirtualHostAsync();
        await using var broker = await Broker.ConnectAsync(connectionString);
        var shipments = await broker.BindQueueAsync("ShipOrder");
        await using var instance = RabbitMqInstance.Create(
            connectionString: null,
            configureServices: services => services.AddSingleton(broker.Connection));
        await Orders.PayAsync(instance, "order-1");

        // Act
        await instance.Engine.SendDueMessagesAsync(10, _cancellationToken);

        // Assert
        var shipment = await shipments.ReadOneAsync();
        shipment.MessageId.ShouldBe("order-1:ship");
    }

    [Fact]
    public async Task WithoutAConnectionASendThrowsInvalidOperationException()
    {
        // Arrange
        await using var instance = RabbitMqInstance.Create(connectionString: null);
        await Orders.PayAsync(instance, "order-1");
        var transport = instance.Services.GetRequiredService<Messaging.IMessageTransport>();
        var message = new Messaging.OutgoingMessage
        {
            MessageId = "order-1:ship",
            WorkflowId = "order-1",
            MessageName = "ShipOrder",
            MessageType = typeof(ShipOrder),
            Message = new ShipOrder("order-1"),
            Payload = """{"orderId":"order-1"}""",
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        // Act
        var act = () => transport.SendAsync(message, _cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<InvalidOperationException>()).Message.ShouldContain(nameof(IConnection));
    }
}
