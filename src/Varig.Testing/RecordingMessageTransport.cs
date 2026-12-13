using Varig.Messaging;

namespace Varig.Testing;

internal sealed class RecordingMessageTransport : IMessageTransport
{
    private readonly Lock _gate = new();
    private readonly List<OutgoingMessage> _sentMessages = [];

    public IReadOnlyList<OutgoingMessage> GetSentMessages()
    {
        lock (_gate)
        {
            return [.. _sentMessages];
        }
    }

    public Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        lock (_gate)
        {
            _sentMessages.Add(message);
        }

        return Task.CompletedTask;
    }
}
