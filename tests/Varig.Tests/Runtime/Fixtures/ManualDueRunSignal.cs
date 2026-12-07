using System.Threading.Channels;
using Varig.Storage;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ManualDueRunSignal : IDueRunSignal
{
    private readonly Channel<bool> _signals = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Fire() => _signals.Writer.TryWrite(true);

    public Task WaitAsync(CancellationToken cancellationToken) => _signals.Reader.ReadAsync(cancellationToken).AsTask();
}
