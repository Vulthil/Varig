namespace Varig.RabbitMq;

internal sealed class RabbitMqOptions
{
    private readonly Dictionary<Type, IEventReceiver> _receivers = [];

    public string? ConnectionString { get; set; }

    public string? QueueName { get; set; }

    public ushort PrefetchCount { get; set; } = 16;

    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    public IReadOnlyCollection<IEventReceiver> Receivers => _receivers.Values;

    public void AddReceiver(IEventReceiver receiver) => _receivers[receiver.EventType] = receiver;

    public void Validate()
    {
        if (_receivers.Count > 0 && string.IsNullOrWhiteSpace(QueueName))
        {
            throw new InvalidOperationException(
                "UseRabbitMq receives events, so it needs a QueueName: the name of this application's queue.");
        }
    }
}
