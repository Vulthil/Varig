using System.Text;
using System.Threading.Channels;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Varig.Shared;

namespace Varig.RabbitMq.Tests.Fixtures;

// The test's own view of the broker: it binds and reads queues, and publishes as another service would.
internal sealed class Broker : IAsyncDisposable
{
    private readonly IChannel _channel;

    private Broker(IConnection connection, IChannel channel)
    {
        Connection = connection;
        _channel = channel;
    }

    public IConnection Connection { get; }

    public static async Task<Broker> ConnectAsync(string connectionString)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connection = await new ConnectionFactory { Uri = new Uri(connectionString) }.CreateConnectionAsync(cancellationToken);
        var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        return new Broker(connection, channel);
    }

    public async Task<Channel<DeliveredMessage>> BindQueueAsync(string exchange)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await _channel.ExchangeDeclareAsync(exchange, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        var queue = await _channel.QueueDeclareAsync(cancellationToken: cancellationToken);
        await _channel.QueueBindAsync(queue.QueueName, exchange, string.Empty, cancellationToken: cancellationToken);
        return await ConsumeAsync(queue.QueueName);
    }

    public async Task<Channel<DeliveredMessage>> ConsumeAsync(string queue)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var deliveries = Channel.CreateUnbounded<DeliveredMessage>();
        var channel = await Connection.CreateChannelAsync(cancellationToken: cancellationToken);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) =>
        {
            // The body's memory belongs to the client only until the handler returns.
            var properties = delivery.BasicProperties;
            var workflowId = properties.Headers?.TryGetValue("varig-workflow-id", out var value) == true && value is byte[] bytes
                ? Encoding.UTF8.GetString(bytes)
                : null;
            deliveries.Writer.TryWrite(new DeliveredMessage(
                delivery.Exchange,
                Encoding.UTF8.GetString(delivery.Body.Span),
                properties.MessageId,
                properties.Type,
                properties.ContentType,
                properties.Persistent,
                workflowId));
            return Task.CompletedTask;
        };
        await channel.BasicConsumeAsync(queue, autoAck: true, consumer, cancellationToken);
        return deliveries;
    }

    public async Task PublishAsync(string exchange, string body, string? messageId = "message-1")
    {
        var properties = new BasicProperties { MessageId = messageId, ContentType = "application/json" };
        await _channel.BasicPublishAsync(
            exchange,
            string.Empty,
            mandatory: false,
            properties,
            Encoding.UTF8.GetBytes(body),
            TestContext.Current.CancellationToken);
    }

    public async Task BindAsync(string queue, string exchange)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await _channel.ExchangeDeclareAsync(exchange, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        await _channel.QueueBindAsync(queue, exchange, string.Empty, cancellationToken: cancellationToken);
    }

    public Task DeleteExchangeAsync(string exchange) =>
        _channel.ExchangeDeleteAsync(exchange, cancellationToken: TestContext.Current.CancellationToken);

    public async Task<uint> CountMessagesAsync(string queue) =>
        (await _channel.QueueDeclarePassiveAsync(queue, TestContext.Current.CancellationToken)).MessageCount;

    // A passive declare of a missing exchange or queue closes the channel, so it runs on a channel of its own.
    public async Task<bool> ExchangeExistsAsync(string exchange) =>
        await ExistsAsync(channel => channel.ExchangeDeclarePassiveAsync(exchange, TestContext.Current.CancellationToken));

    public async Task<bool> QueueExistsAsync(string queue) =>
        await ExistsAsync(channel => channel.QueueDeclarePassiveAsync(queue, TestContext.Current.CancellationToken));

    public async ValueTask DisposeAsync()
    {
        await _channel.DisposeAsync();
        await Connection.CloseAsync();
        await Connection.DisposeAsync();
    }

    private async Task<bool> ExistsAsync(Func<IChannel, Task> declare)
    {
        await using var channel = await Connection.CreateChannelAsync(cancellationToken: TestContext.Current.CancellationToken);
        try
        {
            await declare(channel);
            return true;
        }
        catch (OperationInterruptedException exception) when (exception.ShutdownReason?.ReplyCode == 404)
        {
            return false;
        }
    }
}
