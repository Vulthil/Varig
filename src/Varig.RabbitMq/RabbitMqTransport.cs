using System.Text;
using RabbitMQ.Client;
using Varig.Messaging;

namespace Varig.RabbitMq;

internal sealed class RabbitMqTransport(RabbitMqConnection connection) : IMessageTransport, IAsyncDisposable
{
    public const string WorkflowIdHeader = "varig-workflow-id";

    // A channel serves one caller at a time, so sends from the relay and from SendDueMessagesAsync take turns.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<string> _declaredExchanges = new(StringComparer.Ordinal);
    private IChannel? _channel;

    public async Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await PublishAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Someone may have deleted the exchange, or declared it with another type; the next send declares it again.
            _declaredExchanges.Remove(message.MessageName);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
        {
            await _channel.DisposeAsync().ConfigureAwait(false);
        }

        _gate.Dispose();
    }

    private async Task PublishAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        var channel = await GetChannelAsync(cancellationToken).ConfigureAwait(false);
        if (!_declaredExchanges.Contains(message.MessageName))
        {
            await channel
                .ExchangeDeclareAsync(message.MessageName, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            _declaredExchanges.Add(message.MessageName);
        }

        var headers = new Dictionary<string, object?>(StringComparer.Ordinal) { [WorkflowIdHeader] = message.WorkflowId };
        RabbitMqTracing.InjectCurrentTrace(headers);
        var properties = new BasicProperties
        {
            MessageId = message.MessageId,
            Type = message.MessageName,
            ContentType = "application/json",
            Persistent = true,
            Timestamp = new AmqpTimestamp(message.CreatedAt.ToUnixTimeSeconds()),
            Headers = headers,
        };

        // With publisher confirms tracked, the publish completes when the broker took the message, and throws when the
        // broker refused it or, through the mandatory flag, when no queue is bound to the exchange. The message then
        // stays in the outbox.
        await channel
            .BasicPublishAsync(
                message.MessageName,
                routingKey: string.Empty,
                mandatory: true,
                properties,
                Encoding.UTF8.GetBytes(message.Payload),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true } channel)
        {
            return channel;
        }

        // The broker closes the channel after an error on it, such as a declare that conflicts with an existing exchange.
        if (_channel is not null)
        {
            await _channel.DisposeAsync().ConfigureAwait(false);
            _channel = null;
        }

        var amqpConnection = await connection.GetAsync(cancellationToken).ConfigureAwait(false);
        _channel = await amqpConnection
            .CreateChannelAsync(
                new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
                cancellationToken)
            .ConfigureAwait(false);
        return _channel;
    }
}
