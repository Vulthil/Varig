using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Varig.Messaging;

namespace Varig.RabbitMq;

internal sealed class RabbitMqConsumer : BackgroundService
{
    // A quorum queue counts how often it gave out a message in one of these headers: RabbitMQ 4 counts a nack with
    // requeue in the first, RabbitMQ 3 in the second. The wait grows with the count while the store stays down.
    private const string AcquiredCountHeader = "x-acquired-count";
    private const string DeliveryCountHeader = "x-delivery-count";

    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);

    private readonly RabbitMqConnection _connection;
    private readonly RabbitMqOptions _options;
    private readonly IWorkflowClient _client;
    private readonly IEventRegistry _eventRegistry;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly bool _workerEnabled;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    // Held while a delivery is handled, so the stop sets _closing only between deliveries: the broker answers a write
    // on a closing channel by closing the whole connection.
    private readonly SemaphoreSlim _handling = new(1, 1);
    private Dictionary<string, IEventReceiver> _receiversByExchange = new(StringComparer.Ordinal);
    private IChannel? _channel;
    private bool _closing;

    public RabbitMqConsumer(
        RabbitMqConnection connection,
        RabbitMqOptions options,
        IWorkflowClient client,
        IEventRegistry eventRegistry,
        JsonSerializerOptions serializerOptions,
        bool workerEnabled,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory)
    {
        _connection = connection;
        _options = options;
        _client = client;
        _eventRegistry = eventRegistry;
        _serializerOptions = serializerOptions;
        _workerEnabled = workerEnabled;
        _timeProvider = timeProvider;
        _logger = loggerFactory.CreateLogger<RabbitMqConsumer>();
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // The event registrations are complete only when the host starts, because AddEvent can follow UseRabbitMq.
        if (_workerEnabled)
        {
            _receiversByExchange = CreateReceiversByExchange();
        }

        return base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        await _handling.WaitAsync(cancellationToken).ConfigureAwait(false);
        _closing = true;
        _handling.Release();

        // Closing the channel waits for the handler of the next delivery, which waits for the gate, so the gate is
        // free before the close. That handler sees _closing and leaves its delivery unsettled.
        if (_channel is { } channel)
        {
            _channel = null;
            await channel.CloseAsync(CancellationToken.None).ConfigureAwait(false);
            await channel.DisposeAsync().ConfigureAwait(false);
        }
    }

    public override void Dispose()
    {
        _handling.Dispose();
        base.Dispose();
    }

    internal static TimeSpan GetRetryDelay(IReadOnlyBasicProperties properties, TimeSpan retryDelay)
    {
        var deliveryCount = Math.Max(
            ReadCount(properties, AcquiredCountHeader),
            ReadCount(properties, DeliveryCountHeader));
        var factor = Math.Pow(2, Math.Clamp(deliveryCount, 0, 30));
        return TimeSpan.FromTicks((long)Math.Min(retryDelay.Ticks * factor, MaxRetryDelay.Ticks));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_receiversByExchange.Count == 0)
        {
            return;
        }

        try
        {
            await StartConsumingWithRetriesAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stopped before the broker could be reached.
        }
    }

    private Dictionary<string, IEventReceiver> CreateReceiversByExchange()
    {
        var receiversByExchange = new Dictionary<string, IEventReceiver>(StringComparer.Ordinal);
        foreach (var receiver in _options.Receivers)
        {
            var eventType = receiver.EventType;
            if (!_eventRegistry.HasCorrelationKey(eventType))
            {
                throw new InvalidOperationException(
                    $"UseRabbitMq receives '{eventType}', which has no correlation key. Register one with AddEvent<{eventType.Name}>(workflowEvent => ...) in AddVarig.");
            }

            var eventName = _eventRegistry.GetEventName(eventType);
            if (!receiversByExchange.TryAdd(eventName, receiver))
            {
                throw new InvalidOperationException(
                    $"UseRabbitMq receives '{receiversByExchange[eventName].EventType}' and '{eventType}', which share the event name '{eventName}'. Give one a name of its own with AddEvent.");
            }
        }

        return receiversByExchange;
    }

    private async Task StartConsumingWithRetriesAsync(CancellationToken stoppingToken)
    {
        var attempt = 0;
        while (true)
        {
            try
            {
                await StartConsumingAsync(stoppingToken).ConfigureAwait(false);
                return;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                var delay = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 30));
                attempt++;
                Log.ConsumerStartFailed(_logger, exception, _options.QueueName!, delay);
                await Task.Delay(delay, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task StartConsumingAsync(CancellationToken stoppingToken)
    {
        var connection = await _connection.GetAsync(stoppingToken).ConfigureAwait(false);
        var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken).ConfigureAwait(false);
        try
        {
            await DeclareTopologyAsync(channel, stoppingToken).ConfigureAwait(false);
            await channel.BasicQosAsync(0, _options.PrefetchCount, global: false, stoppingToken).ConfigureAwait(false);
            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, delivery) => HandleAsync(channel, delivery, stoppingToken);
            _channel = channel;
            await channel.BasicConsumeAsync(_options.QueueName!, autoAck: false, consumer, stoppingToken).ConfigureAwait(false);
        }
        catch
        {
            _channel = null;
            await channel.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task DeclareTopologyAsync(IChannel channel, CancellationToken cancellationToken)
    {
        var queueName = _options.QueueName!;
        var errorName = $"{queueName}.error";
        await channel.ExchangeDeclareAsync(errorName, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await channel.QueueDeclareAsync(errorName, durable: true, exclusive: false, autoDelete: false, QuorumQueue(), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await channel.QueueBindAsync(errorName, errorName, string.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);

        var arguments = QuorumQueue();
        arguments["x-dead-letter-exchange"] = errorName;
        await channel.QueueDeclareAsync(queueName, durable: true, exclusive: false, autoDelete: false, arguments, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        foreach (var exchange in _receiversByExchange.Keys)
        {
            await channel.ExchangeDeclareAsync(exchange, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            await channel.QueueBindAsync(queueName, exchange, string.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    private static long ReadCount(IReadOnlyBasicProperties properties, string header) =>
        properties.Headers?.TryGetValue(header, out var value) == true && value is IConvertible count
            ? count.ToInt64(CultureInfo.InvariantCulture)
            : 0;

    private static Dictionary<string, object?> QuorumQueue() => new(StringComparer.Ordinal) { ["x-queue-type"] = "quorum" };

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken stoppingToken)
    {
        await _handling.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            // A delivery left unsettled returns to the queue when the channel closes.
            if (!_closing)
            {
                await ReceiveAsync(channel, delivery, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping. The delivery stays unsettled and returns to the queue.
        }
        finally
        {
            _handling.Release();
        }
    }

    private async Task ReceiveAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken stoppingToken)
    {
        var messageId = delivery.BasicProperties.MessageId;
        using var activity = RabbitMqTracing.StartReceive(delivery.Exchange, delivery.BasicProperties);
        if (!_receiversByExchange.TryGetValue(delivery.Exchange, out var receiver))
        {
            Log.UnknownExchange(_logger, messageId, _options.QueueName!, delivery.Exchange);
            activity?.SetStatus(ActivityStatusCode.Error, "No event is received from the exchange.");
            await RejectAsync(channel, delivery).ConfigureAwait(false);
            return;
        }

        object workflowEvent;
        try
        {
            workflowEvent = receiver.Deserialize(delivery.Body, _serializerOptions);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            RabbitMqTracing.RecordException(activity, exception);
            Log.EventRejected(_logger, exception, messageId, delivery.Exchange);
            await RejectAsync(channel, delivery).ConfigureAwait(false);
            return;
        }

        try
        {
            await receiver.ReceiveAsync(_client, workflowEvent, messageId, stoppingToken).ConfigureAwait(false);
        }
        catch (ArgumentException exception)
        {
            RabbitMqTracing.RecordException(activity, exception);
            Log.EventRejected(_logger, exception, messageId, delivery.Exchange);
            await RejectAsync(channel, delivery).ConfigureAwait(false);
            return;
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            RabbitMqTracing.RecordException(activity, exception);
            var delay = GetRetryDelay(delivery.BasicProperties, _options.RetryDelay);
            Log.ReceiveFailed(_logger, exception, messageId, delivery.Exchange, delay);
            await Task.Delay(delay, _timeProvider, stoppingToken).ConfigureAwait(false);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task RejectAsync(IChannel channel, BasicDeliverEventArgs delivery) =>
        await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, CancellationToken.None).ConfigureAwait(false);
}
