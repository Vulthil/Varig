using Microsoft.Extensions.Logging;
using Varig.Storage;

namespace Varig.Runtime;

internal sealed class LeaseRenewal : IAsyncDisposable
{
    private readonly IWorkflowStore _store;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _leaseDuration;
    private readonly ILogger _logger;
    private readonly RunCancellation _cancellation;
    private readonly CancellationTokenSource _execution;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _renewing;

    public LeaseRenewal(
        IWorkflowStore store,
        WorkflowLease lease,
        TimeProvider timeProvider,
        TimeSpan leaseDuration,
        ILogger logger,
        RunCancellation cancellation,
        CancellationToken cancellationToken)
    {
        _store = store;
        _timeProvider = timeProvider;
        _leaseDuration = leaseDuration;
        _logger = logger;
        _cancellation = cancellation;
        _execution = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Lease = lease;
        _renewing = RenewUntilStoppedAsync(_stop.Token);
    }

    public WorkflowLease Lease { get; private set; }

    public CancellationToken ExecutionToken => _execution.Token;

    public bool IsLeaseLost { get; private set; }

    public async Task StopAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _renewing.ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _stop.Dispose();
        _execution.Dispose();
    }

    private async Task RenewUntilStoppedAsync(CancellationToken stopToken)
    {
        // Renewing every third of the duration leaves room for two failed renewals before the lease expires.
        var interval = _leaseDuration / 3;
        try
        {
            while (true)
            {
                await Task.Delay(interval, _timeProvider, stopToken).ConfigureAwait(false);
                var now = _timeProvider.GetUtcNowInMicroseconds();
                if (now >= Lease.ExpiresAt || !await IsStillHeldAfterRenewalAsync(now, stopToken).ConfigureAwait(false))
                {
                    // An expired lease may belong to another instance already, so the execution stops as if it had
                    // lost the lease: the step's work must not overlap with another instance's execution.
                    IsLeaseLost = true;
                    await _execution.CancelAsync().ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stopToken.IsCancellationRequested)
        {
            // The execution ended, so the lease no longer needs renewing.
        }
    }

    private async Task<bool> IsStillHeldAfterRenewalAsync(DateTimeOffset now, CancellationToken stopToken)
    {
        try
        {
            if (await _store.RenewLeaseAsync(Lease, now + _leaseDuration, stopToken).ConfigureAwait(false) is not { } renewed)
            {
                return false;
            }

            Lease = renewed;
        }
        catch (Exception exception) when (!stopToken.IsCancellationRequested)
        {
            Log.LeaseRenewalFailed(_logger, exception, Lease.WorkflowId);
            return true;
        }

        await ReadCancelRequestAsync(stopToken).ConfigureAwait(false);
        return true;
    }

    // A cancel requested while the run executes does not wake it, so the renewal is where the execution learns of it.
    private async Task ReadCancelRequestAsync(CancellationToken stopToken)
    {
        if (_cancellation.IsRequested)
        {
            return;
        }

        try
        {
            if (await _store.GetRunAsync(Lease.WorkflowId, stopToken).ConfigureAwait(false) is { CancelRequestedAt: not null } run)
            {
                _cancellation.Request(run.CancelReason);
            }
        }
        catch (Exception exception) when (!stopToken.IsCancellationRequested)
        {
            Log.CancelRequestReadFailed(_logger, exception, Lease.WorkflowId);
        }
    }
}
