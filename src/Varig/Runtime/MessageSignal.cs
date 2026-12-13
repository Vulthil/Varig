using System.Threading.Channels;

namespace Varig.Runtime;

// Wakes this instance's relay when a run on this instance saves a message, so the message leaves at once instead of at
// the next poll. A relay on another instance finds the message when it polls.
internal sealed class MessageSignal
{
    private readonly Channel<bool> _signals = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Notify() => _signals.Writer.TryWrite(true);

    public async Task WaitAsync(CancellationToken cancellationToken) =>
        await _signals.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
}
