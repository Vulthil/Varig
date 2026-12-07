using System.Threading.Channels;
using Varig.Shared;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class StepGate : IDisposable
{
    private readonly SemaphoreSlim _passes = new(0);
    private readonly Channel<string> _started = Channel.CreateUnbounded<string>();
    private readonly Channel<string> _canceled = Channel.CreateUnbounded<string>();

    public async Task PassAsync(StepContext step)
    {
        _started.Writer.TryWrite(step.WorkflowId);
        try
        {
            await _passes.WaitAsync(step.CancellationToken);
        }
        catch (OperationCanceledException)
        {
            _canceled.Writer.TryWrite(step.WorkflowId);
            throw;
        }
    }

    public void Open(int count = 1) => _passes.Release(count);

    public Task<string> WaitForStartAsync(CancellationToken cancellationToken) =>
        _started.Reader.ReadAsync(cancellationToken).WithinHangGuard();

    public Task<string> WaitForCancellationAsync(CancellationToken cancellationToken) =>
        _canceled.Reader.ReadAsync(cancellationToken).WithinHangGuard();

    public void Dispose() => _passes.Dispose();
}
