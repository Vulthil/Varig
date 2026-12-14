using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;
using Varig.Messaging;
using Varig.RabbitMq.Tests.Fixtures;

namespace Varig.RabbitMq.Tests;

public sealed class RegistrationTests
{
    private const string UnusedConnectionString = "amqp://localhost";

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public void ReceivingAnEventWithoutAQueueNameThrowsInvalidOperationException()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddVarig(varig => varig.UseRabbitMq(rabbit => rabbit.Receive<PaymentReceived>()));

        // Assert
        act.ShouldThrow<InvalidOperationException>().Message.ShouldContain(nameof(RabbitMqBuilder.QueueName));
    }

    [Fact]
    public void APrefetchCountOfZeroThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddVarig(varig => varig.UseRabbitMq(rabbit => rabbit.PrefetchCount = 0));

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ARetryDelayOfZeroThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        var act = () => services.AddVarig(varig => varig.UseRabbitMq(rabbit => rabbit.RetryDelay = TimeSpan.Zero));

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task ASecondUseRabbitMqConfiguresTheSameTransport()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton<Storage.IWorkflowStore>(new Varig.Testing.InMemoryWorkflowStore());

        // Act
        services.AddVarig(varig => varig
            .UseRabbitMq(rabbit => rabbit.QueueName = "orders")
            .UseRabbitMq(rabbit => rabbit.Receive<PaymentReceived>()));

        // Assert
        await using var provider = services.BuildServiceProvider();
        provider.GetServices<IHostedService>().OfType<RabbitMqConsumer>().ShouldHaveSingleItem();
        provider.GetServices<IMessageTransport>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ReceivingAnEventWithoutACorrelationKeyFailsTheStart()
    {
        // Arrange
        await using var instance = RabbitMqInstance.Create(
            UnusedConnectionString,
            configureVarig: varig => varig.AddWorkflow<OrderWorkflow>());

        // Act
        var act = () => instance.Consumer.StartAsync(_cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<InvalidOperationException>()).Message.ShouldContain(nameof(PaymentReceived));
    }

    [Fact]
    public async Task ReceivingTwoEventsThatShareANameFailsTheStart()
    {
        // Arrange
        await using var instance = RabbitMqInstance.Create(
            UnusedConnectionString,
            configureRabbitMq: rabbit => rabbit
                .Receive<Fixtures.Billing.Refunded>()
                .Receive<Fixtures.Shipping.Refunded>(),
            configureVarig: varig =>
            {
                RabbitMqInstance.AddOrders(varig);
                varig.AddEvent<Fixtures.Billing.Refunded>(refund => refund.OrderId);
                varig.AddEvent<Fixtures.Shipping.Refunded>(refund => refund.OrderId);
            });

        // Act
        var act = () => instance.Consumer.StartAsync(_cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<InvalidOperationException>()).Message.ShouldContain("'Refunded'");
    }

    [Theory]
    [InlineData("x-acquired-count", 0, 1)]
    [InlineData("x-acquired-count", 3, 8)]
    [InlineData("x-acquired-count", 9, 300)]
    [InlineData("x-acquired-count", 40, 300)]
    [InlineData("x-delivery-count", 1, 2)]
    [InlineData("x-delivery-count", 3, 8)]
    public void TheRetryDelayDoublesWithEachDeliveryUpToFiveMinutes(string header, long deliveryCount, int expectedSeconds)
    {
        // Arrange
        var properties = new BasicProperties
        {
            Headers = new Dictionary<string, object?>(StringComparer.Ordinal) { [header] = deliveryCount },
        };

        // Act
        var delay = RabbitMqConsumer.GetRetryDelay(properties, TimeSpan.FromSeconds(1));

        // Assert
        delay.ShouldBe(TimeSpan.FromSeconds(expectedSeconds));
    }
}
