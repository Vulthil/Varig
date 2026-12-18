using System.Diagnostics.CodeAnalysis;
using Varig.Storage;

namespace Varig.Runtime;

// The lease renewal requests the cancel from its own thread while the workflow runs, so every field is read and written
// with Volatile: the reason is written before the request flag, and read after it.
internal sealed class RunCancellation
{
    private string? _reason;
    private bool _requested;
    private bool _delivered;

    public RunCancellation(WorkflowRun run)
    {
        _reason = run.CancelReason;
        _requested = run.CancelRequestedAt is not null;
    }

    public bool IsRequested => Volatile.Read(ref _requested);

    public bool IsDelivered => Volatile.Read(ref _delivered);

    public void Request(string? reason)
    {
        Volatile.Write(ref _reason, reason);
        Volatile.Write(ref _requested, true);
    }

    public bool TryDeliver(string workflowId, [NotNullWhen(true)] out WorkflowCanceledException? exception)
    {
        if (!IsRequested || IsDelivered)
        {
            exception = null;
            return false;
        }

        Volatile.Write(ref _delivered, true);
        exception = new WorkflowCanceledException(workflowId, Volatile.Read(ref _reason));
        return true;
    }
}
