using System.Threading.Channels;
using Varig.Messaging;
using Varig.Shared;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class SignalingTransport : IMessageTransport
{
    private readonly Channel<OutgoingMessage> _sent = Channel.CreateUnbounded<OutgoingMessage>();

    public Task<OutgoingMessage> WaitForMessageAsync(CancellationToken cancellationToken) =>
        _sent.Reader.ReadAsync(cancellationToken).WithinHangGuard();

    public Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        _sent.Writer.TryWrite(message);
        return Task.CompletedTask;
    }
}
