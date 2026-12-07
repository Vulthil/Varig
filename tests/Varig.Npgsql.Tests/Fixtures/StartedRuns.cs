using System.Threading.Channels;
using Varig.Shared;

namespace Varig.Npgsql.Tests.Fixtures;

internal sealed class StartedRuns
{
    private readonly Channel<string> _started = Channel.CreateUnbounded<string>();

    public void Record(StepContext step) => _started.Writer.TryWrite(step.WorkflowId);

    public Task<string> WaitForNextAsync(CancellationToken cancellationToken) =>
        _started.Reader.ReadAsync(cancellationToken).WithinHangGuard();
}
