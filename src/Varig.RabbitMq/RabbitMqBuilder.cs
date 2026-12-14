namespace Varig.RabbitMq;

/// <summary>Configures how Varig connects to RabbitMQ, and which events this application receives from it.</summary>
/// <remarks>
/// <para>
/// Each message that a run sends goes to a durable fanout exchange named after the message, as
/// <see cref="VarigBuilder.AddMessage{TMessage}(string)"/> registered it. Bind the queues of the services that handle the
/// message to that exchange.
/// </para>
/// <para>
/// Each event that <see cref="Receive{TEvent}"/> registers comes from a durable fanout exchange named after the event, as
/// <see cref="VarigBuilder.AddEvent{TEvent}(string)"/> registered it. Varig binds this application's queue,
/// <see cref="QueueName"/>, to each of these exchanges, and declares the exchanges and queues it uses when it starts.
/// </para>
/// </remarks>
public sealed class RabbitMqBuilder
{
    private readonly RabbitMqOptions _options;

    internal RabbitMqBuilder(RabbitMqOptions options) => _options = options;

    /// <summary>Gets or sets the AMQP URI of the broker, such as <c>amqp://user:password@localhost:5672/vhost</c>.</summary>
    /// <value>
    /// <see langword="null"/> by default: Varig then uses the <c>RabbitMQ.Client.IConnection</c> that is registered in
    /// the services, for example by Aspire's <c>AddRabbitMQClient</c>.
    /// </value>
    public string? ConnectionString
    {
        get => _options.ConnectionString;
        set => _options.ConnectionString = value;
    }

    /// <summary>Gets or sets the name of this application's queue, which receives the events that it waits for.</summary>
    /// <value>
    /// <see langword="null"/> by default. Required when <see cref="Receive{TEvent}"/> registers an event. Give each
    /// application its own queue; its instances share it. Messages that Varig cannot use move to the queue
    /// <c>{QueueName}.error</c>.
    /// </value>
    public string? QueueName
    {
        get => _options.QueueName;
        set => _options.QueueName = value;
    }

    /// <summary>Gets or sets how many unacknowledged messages the broker gives each instance at a time.</summary>
    /// <value>16 by default.</value>
    /// <exception cref="ArgumentOutOfRangeException">The value is 0.</exception>
    public ushort PrefetchCount
    {
        get => _options.PrefetchCount;
        set
        {
            ArgumentOutOfRangeException.ThrowIfZero(value);
            _options.PrefetchCount = value;
        }
    }

    /// <summary>Gets or sets how long Varig waits before it returns an event that it could not store to the queue.</summary>
    /// <value>
    /// One second by default. The wait doubles with each delivery of the same message, up to five minutes, so a store
    /// that is down for a while gets fewer tries.
    /// </value>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public TimeSpan RetryDelay
    {
        get => _options.RetryDelay;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _options.RetryDelay = value;
        }
    }

    /// <summary>
    /// Receives an event type from RabbitMQ, and gives each event to <see cref="IWorkflowClient.ReceiveEventAsync"/>,
    /// which wakes the runs that wait for it.
    /// </summary>
    /// <typeparam name="TEvent">
    /// The event type. Register its correlation key with <see cref="VarigBuilder.AddEvent{TEvent}(Func{TEvent, string})"/>.
    /// </typeparam>
    /// <returns>This builder, to chain registrations.</returns>
    public RabbitMqBuilder Receive<TEvent>()
        where TEvent : class
    {
        _options.AddReceiver(new EventReceiver<TEvent>());
        return this;
    }
}
