using System.Threading.Channels;
using Varig.Shared;
using Varig.Storage;
using Varig.Testing;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ObservedStore : IWorkflowStore
{
    private readonly IWorkflowStore _inner = new InMemoryWorkflowStore();
    private readonly Channel<string> _completions = Channel.CreateUnbounded<string>();
    private readonly Channel<WorkflowLease?> _renewals = Channel.CreateUnbounded<WorkflowLease?>();
    private readonly Lock _gate = new();
    private int _acquisitions;
    private int _failingAcquisitions;
    private int _messageAcquisitions;
    private int _failingMessageAcquisitions;
    private int _failingRenewals;
    private int _failingDeletes;
    private int _failingPublishes;

    public int Acquisitions
    {
        get
        {
            lock (_gate)
            {
                return _acquisitions;
            }
        }
    }

    public int MessageAcquisitions
    {
        get
        {
            lock (_gate)
            {
                return _messageAcquisitions;
            }
        }
    }

    public void FailMessageAcquisitions(int count)
    {
        lock (_gate)
        {
            _failingMessageAcquisitions = count;
        }
    }

    public void FailAcquisitions(int count)
    {
        lock (_gate)
        {
            _failingAcquisitions = count;
        }
    }

    public void FailDeletes(int count)
    {
        lock (_gate)
        {
            _failingDeletes = count;
        }
    }

    public void FailPublishes(int count)
    {
        lock (_gate)
        {
            _failingPublishes = count;
        }
    }

    public void FailRenewals(int count)
    {
        lock (_gate)
        {
            _failingRenewals = count;
        }
    }

    public Task<string> WaitForCompletionAsync(CancellationToken cancellationToken) =>
        _completions.Reader.ReadAsync(cancellationToken).WithinHangGuard();

    public Task<WorkflowLease?> WaitForRenewalAsync(CancellationToken cancellationToken) =>
        _renewals.Reader.ReadAsync(cancellationToken).WithinHangGuard();

    public Task<WorkflowRun> CreateRunAsync(WorkflowRun run, CancellationToken cancellationToken) =>
        _inner.CreateRunAsync(run, cancellationToken);

    public Task<WorkflowRun?> GetRunAsync(string workflowId, CancellationToken cancellationToken) =>
        _inner.GetRunAsync(workflowId, cancellationToken);

    public Task<IReadOnlyList<WorkflowRun>> AcquireDueRunsAsync(
        string owner,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        int maxCount,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _acquisitions++;
            if (TakeFailure(ref _failingAcquisitions))
            {
                throw new InvalidOperationException("The store is down.");
            }
        }

        return _inner.AcquireDueRunsAsync(owner, now, leaseDuration, maxCount, cancellationToken);
    }

    public async Task<WorkflowLease?> RenewLeaseAsync(WorkflowLease lease, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        WorkflowLease? renewed = null;
        try
        {
            lock (_gate)
            {
                if (TakeFailure(ref _failingRenewals))
                {
                    throw new InvalidOperationException("The store is down.");
                }
            }

            renewed = await _inner.RenewLeaseAsync(lease, expiresAt, cancellationToken);
            return renewed;
        }
        finally
        {
            _renewals.Writer.TryWrite(renewed);
        }
    }

    public Task ReleaseLeaseAsync(WorkflowLease lease, CancellationToken cancellationToken) =>
        _inner.ReleaseLeaseAsync(lease, cancellationToken);

    public Task<IReadOnlyList<JournalEntry>> GetJournalAsync(string workflowId, CancellationToken cancellationToken) =>
        _inner.GetJournalAsync(workflowId, cancellationToken);

    public Task SaveJournalEntryAsync(WorkflowLease lease, JournalEntry entry, CancellationToken cancellationToken) =>
        _inner.SaveJournalEntryAsync(lease, entry, cancellationToken);

    public Task SaveMessageAsync(WorkflowLease lease, JournalEntry entry, OutboxMessage message, CancellationToken cancellationToken) =>
        _inner.SaveMessageAsync(lease, entry, message, cancellationToken);

    public Task<IReadOnlyList<OutboxMessage>> AcquireDueMessagesAsync(
        string owner,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        int maxCount,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _messageAcquisitions++;
            if (TakeFailure(ref _failingMessageAcquisitions))
            {
                throw new InvalidOperationException("The store is down.");
            }
        }

        return _inner.AcquireDueMessagesAsync(owner, now, leaseDuration, maxCount, cancellationToken);
    }

    public Task CompleteMessageAsync(MessageLease lease, CancellationToken cancellationToken) =>
        _inner.CompleteMessageAsync(lease, cancellationToken);

    public Task RetryMessageAsync(MessageLease lease, DateTimeOffset dueAt, string error, CancellationToken cancellationToken) =>
        _inner.RetryMessageAsync(lease, dueAt, error, cancellationToken);

    public Task ParkRunAsync(
        WorkflowLease lease,
        DateTimeOffset? wakeAt,
        IReadOnlyList<EventWait> waits,
        bool wakeOnCancel,
        CancellationToken cancellationToken) =>
        _inner.ParkRunAsync(lease, wakeAt, waits, wakeOnCancel, cancellationToken);

    public async Task CompleteRunAsync(WorkflowLease lease, string result, DateTimeOffset finishedAt, CancellationToken cancellationToken)
    {
        await _inner.CompleteRunAsync(lease, result, finishedAt, cancellationToken);
        _completions.Writer.TryWrite(lease.WorkflowId);
    }

    public Task FailRunAsync(WorkflowLease lease, WorkflowError error, DateTimeOffset finishedAt, CancellationToken cancellationToken) =>
        _inner.FailRunAsync(lease, error, finishedAt, cancellationToken);

    public Task CancelRunAsync(WorkflowLease lease, WorkflowError error, DateTimeOffset finishedAt, CancellationToken cancellationToken) =>
        _inner.CancelRunAsync(lease, error, finishedAt, cancellationToken);

    public Task<bool> RequestCancelAsync(
        string workflowId,
        string? reason,
        DateTimeOffset requestedAt,
        CancellationToken cancellationToken) =>
        _inner.RequestCancelAsync(workflowId, reason, requestedAt, cancellationToken);

    public Task<int> DeleteFinishedRunsAsync(DateTimeOffset finishedBefore, int maxCount, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (TakeFailure(ref _failingDeletes))
            {
                throw new InvalidOperationException("The store is down.");
            }
        }

        return _inner.DeleteFinishedRunsAsync(finishedBefore, maxCount, cancellationToken);
    }

    public Task<int> DeleteEventsAsync(DateTimeOffset publishedBefore, int maxCount, CancellationToken cancellationToken) =>
        _inner.DeleteEventsAsync(publishedBefore, maxCount, cancellationToken);

    public Task<bool> DeleteRunAsync(string workflowId, CancellationToken cancellationToken) =>
        _inner.DeleteRunAsync(workflowId, cancellationToken);

    public Task<int> PublishEventAsync(WorkflowEvent workflowEvent, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (TakeFailure(ref _failingPublishes))
            {
                throw new InvalidOperationException("The store is down.");
            }
        }

        return _inner.PublishEventAsync(workflowEvent, cancellationToken);
    }

    public Task<WorkflowEvent?> FindEventAsync(
        string workflowId,
        string eventName,
        string correlationKey,
        CancellationToken cancellationToken) =>
        _inner.FindEventAsync(workflowId, eventName, correlationKey, cancellationToken);

    private static bool TakeFailure(ref int failures)
    {
        if (failures == 0)
        {
            return false;
        }

        failures--;
        return true;
    }
}
