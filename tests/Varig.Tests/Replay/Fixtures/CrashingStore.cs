using Varig.Storage;
using Varig.Testing;

namespace Varig.Tests.Replay.Fixtures;

// Counts only the writes that record a run's progress under its lease. A crash at any other store call happens before
// the engine holds a run, or in the client, so it leaves no run half done.
internal sealed class CrashingStore(IWorkflowStore inner, int? crashAtWrite, CrashPoint crashPoint) : IWorkflowStore
{
    public int WriteCount { get; private set; }

    public StoreWrite? CrashedWrite { get; private set; }

    public Task<WorkflowRun> CreateRunAsync(WorkflowRun run, CancellationToken cancellationToken) =>
        inner.CreateRunAsync(run, cancellationToken);

    public Task<WorkflowRun?> GetRunAsync(string workflowId, CancellationToken cancellationToken) =>
        inner.GetRunAsync(workflowId, cancellationToken);

    public Task<IReadOnlyList<WorkflowRun>> AcquireDueRunsAsync(
        string owner,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        int maxCount,
        CancellationToken cancellationToken) =>
        inner.AcquireDueRunsAsync(owner, now, leaseDuration, maxCount, cancellationToken);

    public Task<WorkflowLease?> RenewLeaseAsync(WorkflowLease lease, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
        inner.RenewLeaseAsync(lease, expiresAt, cancellationToken);

    public Task ReleaseLeaseAsync(WorkflowLease lease, CancellationToken cancellationToken) =>
        inner.ReleaseLeaseAsync(lease, cancellationToken);

    public Task<IReadOnlyList<JournalEntry>> GetJournalAsync(string workflowId, CancellationToken cancellationToken) =>
        inner.GetJournalAsync(workflowId, cancellationToken);

    public Task SaveJournalEntryAsync(WorkflowLease lease, JournalEntry entry, CancellationToken cancellationToken) =>
        WriteAsync(
            new StoreWrite($"save {entry.Kind} '{entry.Name}' as {entry.Status}", entry),
            () => inner.SaveJournalEntryAsync(lease, entry, cancellationToken));

    public Task SaveMessageAsync(WorkflowLease lease, JournalEntry entry, OutboxMessage message, CancellationToken cancellationToken) =>
        WriteAsync(
            new StoreWrite($"save {entry.Kind} '{entry.Name}' with its outbox message", entry),
            () => inner.SaveMessageAsync(lease, entry, message, cancellationToken));

    public Task<IReadOnlyList<OutboxMessage>> AcquireDueMessagesAsync(
        string owner,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        int maxCount,
        CancellationToken cancellationToken) =>
        inner.AcquireDueMessagesAsync(owner, now, leaseDuration, maxCount, cancellationToken);

    public Task CompleteMessageAsync(MessageLease lease, CancellationToken cancellationToken) =>
        inner.CompleteMessageAsync(lease, cancellationToken);

    public Task RetryMessageAsync(MessageLease lease, DateTimeOffset dueAt, string error, CancellationToken cancellationToken) =>
        inner.RetryMessageAsync(lease, dueAt, error, cancellationToken);

    public Task ParkRunAsync(
        WorkflowLease lease,
        DateTimeOffset? wakeAt,
        IReadOnlyList<EventWait> waits,
        bool wakeOnCancel,
        CancellationToken cancellationToken) =>
        WriteAsync(
            new StoreWrite("park the run", Entry: null),
            () => inner.ParkRunAsync(lease, wakeAt, waits, wakeOnCancel, cancellationToken));

    public Task CompleteRunAsync(WorkflowLease lease, string result, DateTimeOffset finishedAt, CancellationToken cancellationToken) =>
        WriteAsync(
            new StoreWrite("complete the run", Entry: null),
            () => inner.CompleteRunAsync(lease, result, finishedAt, cancellationToken));

    public Task FailRunAsync(WorkflowLease lease, WorkflowError error, DateTimeOffset finishedAt, CancellationToken cancellationToken) =>
        WriteAsync(
            new StoreWrite("fail the run", Entry: null),
            () => inner.FailRunAsync(lease, error, finishedAt, cancellationToken));

    public Task CancelRunAsync(WorkflowLease lease, WorkflowError error, DateTimeOffset finishedAt, CancellationToken cancellationToken) =>
        WriteAsync(
            new StoreWrite("cancel the run", Entry: null),
            () => inner.CancelRunAsync(lease, error, finishedAt, cancellationToken));

    public Task<bool> RequestCancelAsync(
        string workflowId,
        string? reason,
        DateTimeOffset requestedAt,
        CancellationToken cancellationToken) =>
        inner.RequestCancelAsync(workflowId, reason, requestedAt, cancellationToken);

    public Task<int> DeleteFinishedRunsAsync(DateTimeOffset finishedBefore, int maxCount, CancellationToken cancellationToken) =>
        inner.DeleteFinishedRunsAsync(finishedBefore, maxCount, cancellationToken);

    public Task<int> DeleteEventsAsync(DateTimeOffset publishedBefore, int maxCount, CancellationToken cancellationToken) =>
        inner.DeleteEventsAsync(publishedBefore, maxCount, cancellationToken);

    public Task<bool> DeleteRunAsync(string workflowId, CancellationToken cancellationToken) =>
        inner.DeleteRunAsync(workflowId, cancellationToken);

    public Task<int> PublishEventAsync(WorkflowEvent workflowEvent, CancellationToken cancellationToken) =>
        inner.PublishEventAsync(workflowEvent, cancellationToken);

    public Task<WorkflowEvent?> FindEventAsync(
        string workflowId,
        string eventName,
        string correlationKey,
        CancellationToken cancellationToken) =>
        inner.FindEventAsync(workflowId, eventName, correlationKey, cancellationToken);

    private async Task WriteAsync(StoreWrite write, Func<Task> save)
    {
        var crashes = ++WriteCount == crashAtWrite;
        if (crashes && crashPoint == CrashPoint.BeforeSave)
        {
            throw Crash(write);
        }

        await save();
        if (crashes)
        {
            throw Crash(write);
        }
    }

    private SimulatedCrashException Crash(StoreWrite write)
    {
        CrashedWrite = write;
        return new SimulatedCrashException($"Simulated crash {crashPoint} of write {WriteCount}: {write.Description}.");
    }
}
