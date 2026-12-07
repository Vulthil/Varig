using Varig.Storage;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class FailingDueRunSignal : IDueRunSignal
{
    public Task WaitAsync(CancellationToken cancellationToken) =>
        Task.FromException(new InvalidOperationException("The signal is down."));
}
