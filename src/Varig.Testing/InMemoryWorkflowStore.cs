using Varig.Storage;

namespace Varig.Testing;

/// <summary>
/// An <see cref="IWorkflowStore"/> that keeps everything in memory, for tests. It keeps every promise of the store
/// contract, and it can simulate a crash around the save of a journal entry.
/// </summary>
/// <remarks>
/// <see cref="WorkflowTestHost"/> uses it. It implements the store contract explicitly, so its store methods are reachable
/// only through the experimental <see cref="IWorkflowStore"/>. The store is thread-safe. Its contents are lost when it is
/// garbage collected.
/// </remarks>
public sealed class InMemoryWorkflowStore : IWorkflowStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, StoredRun> _runs = new(StringComparer.Ordinal);
    private readonly List<WorkflowEvent> _events = [];
    private readonly Dictionary<string, OutboxMessage> _messages = new(StringComparer.Ordinal);
    private readonly List<CrashTrigger> _crashTriggers = [];

    /// <summary>
    /// Makes the next save of an operation's journal entry throw a <see cref="SimulatedCrashException"/>, as if the
    /// instance that executes the run crashed.
    /// </summary>
    /// <param name="operationName">The name of the step, timer, event wait, child workflow, or send whose next save crashes.</param>
    /// <param name="point">Whether the crash happens before or after the entry is saved.</param>
    /// <exception cref="ArgumentException"><paramref name="operationName"/> is empty.</exception>
    public void SimulateCrash(string operationName, CrashPoint point)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);
        lock (_gate)
        {
            _crashTriggers.Add(new CrashTrigger(operationName, point));
        }
    }

    /// <inheritdoc />
    Task<WorkflowRun> IWorkflowStore.CreateRunAsync(WorkflowRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_runs.TryGetValue(run.Id, out var existing))
            {
                return Task.FromResult(existing.Run);
            }

            _runs.Add(run.Id, new StoredRun(run));
            return Task.FromResult(run);
        }
    }

    /// <inheritdoc />
    Task<WorkflowRun?> IWorkflowStore.GetRunAsync(string workflowId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_runs.GetValueOrDefault(workflowId)?.Run);
        }
    }

    /// <inheritdoc />
    Task<IReadOnlyList<WorkflowRun>> IWorkflowStore.AcquireDueRunsAsync(
        string owner,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        int maxCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var leased = new List<WorkflowRun>();
            var due = _runs.Values
                .Where(stored => IsDue(stored.Run, now))
                .OrderBy(stored => stored.Run.WakeAt)
                .ThenBy(stored => stored.Run.CreatedAt)
                .Take(maxCount);
            foreach (var stored in due)
            {
                var lease = new WorkflowLease
                {
                    WorkflowId = stored.Run.Id,
                    Id = Guid.NewGuid(),
                    Owner = owner,
                    ExpiresAt = now + leaseDuration,
                };
                stored.Run = stored.Run with { Lease = lease };
                leased.Add(stored.Run);
            }

            return Task.FromResult<IReadOnlyList<WorkflowRun>>(leased);
        }
    }

    /// <inheritdoc />
    Task<WorkflowLease?> IWorkflowStore.RenewLeaseAsync(WorkflowLease lease, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (FindCurrent(lease) is not { } stored)
            {
                return Task.FromResult<WorkflowLease?>(null);
            }

            var renewed = lease with { ExpiresAt = expiresAt };
            stored.Run = stored.Run with { Lease = renewed };
            return Task.FromResult<WorkflowLease?>(renewed);
        }
    }

    /// <inheritdoc />
    Task IWorkflowStore.ReleaseLeaseAsync(WorkflowLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (FindCurrent(lease) is { } stored)
            {
                stored.Run = stored.Run with { Lease = null };
            }

            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    Task<IReadOnlyList<JournalEntry>> IWorkflowStore.GetJournalAsync(string workflowId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            IReadOnlyList<JournalEntry> journal = _runs.TryGetValue(workflowId, out var stored)
                ? [.. stored.Journal.Values]
                : [];
            return Task.FromResult(journal);
        }
    }

    /// <inheritdoc />
    Task IWorkflowStore.SaveJournalEntryAsync(WorkflowLease lease, JournalEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfCrash(entry.Name, CrashPoint.BeforeSave);
            GetCurrent(lease).Journal[entry.Name] = entry;
            ThrowIfCrash(entry.Name, CrashPoint.AfterSave);
            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    Task IWorkflowStore.SaveMessageAsync(WorkflowLease lease, JournalEntry entry, OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfCrash(entry.Name, CrashPoint.BeforeSave);
            GetCurrent(lease).Journal[entry.Name] = entry;
            _messages.TryAdd(message.Id, message);
            ThrowIfCrash(entry.Name, CrashPoint.AfterSave);
            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    Task<IReadOnlyList<OutboxMessage>> IWorkflowStore.AcquireDueMessagesAsync(
        string owner,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        int maxCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var due = _messages.Values
                .Where(message => message.DueAt <= now && (message.Lease is null || message.Lease.ExpiresAt <= now))
                .OrderBy(message => message.DueAt)
                .ThenBy(message => message.CreatedAt)
                .Take(maxCount)
                .ToList();
            var leased = new List<OutboxMessage>(due.Count);
            foreach (var message in due)
            {
                var lease = new MessageLease
                {
                    MessageId = message.Id,
                    Id = Guid.NewGuid(),
                    Owner = owner,
                    ExpiresAt = now + leaseDuration,
                };
                var withLease = message with { Lease = lease };
                _messages[message.Id] = withLease;
                leased.Add(withLease);
            }

            return Task.FromResult<IReadOnlyList<OutboxMessage>>(leased);
        }
    }

    /// <inheritdoc />
    Task IWorkflowStore.CompleteMessageAsync(MessageLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _messages.Remove(lease.MessageId);
            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    Task IWorkflowStore.RetryMessageAsync(MessageLease lease, DateTimeOffset dueAt, string error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(error);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_messages.TryGetValue(lease.MessageId, out var message) && message.Lease?.Id == lease.Id)
            {
                _messages[lease.MessageId] = message with
                {
                    DueAt = dueAt,
                    Attempts = message.Attempts + 1,
                    LastError = error,
                    Lease = null,
                };
            }

            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    Task IWorkflowStore.ParkRunAsync(
        WorkflowLease lease,
        DateTimeOffset? wakeAt,
        IReadOnlyList<EventWait> waits,
        bool wakeOnCancel,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(waits);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var stored = GetCurrent(lease);
            foreach (var wait in waits)
            {
                if (FindMatch(stored, wait.EventName, wait.CorrelationKey) is { } matchingEvent)
                {
                    wakeAt = Earliest(wakeAt, matchingEvent.PublishedAt);
                }
            }

            if (wakeOnCancel && stored.Run.CancelRequestedAt is { } cancelRequestedAt)
            {
                wakeAt = Earliest(wakeAt, cancelRequestedAt);
            }

            stored.Run = stored.Run with { Status = WorkflowStatus.Parked, WakeAt = wakeAt, Lease = null };
            stored.Waits = [.. waits];
            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    Task IWorkflowStore.CompleteRunAsync(WorkflowLease lease, string result, DateTimeOffset finishedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(result);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            Finish(GetCurrent(lease), run => run with { Status = WorkflowStatus.Completed, Result = result, FinishedAt = finishedAt });
            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    Task IWorkflowStore.FailRunAsync(WorkflowLease lease, WorkflowError error, DateTimeOffset finishedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(error);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            Finish(GetCurrent(lease), run => run with { Status = WorkflowStatus.Failed, Error = error, FinishedAt = finishedAt });
            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    Task IWorkflowStore.CancelRunAsync(WorkflowLease lease, WorkflowError error, DateTimeOffset finishedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(error);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var stored = GetCurrent(lease);
            Finish(stored, run => run with { Status = WorkflowStatus.Canceled, Error = error, FinishedAt = finishedAt });
            RequestCancelOfChildren(stored.Run.Id, stored.Run.CancelReason, finishedAt);
            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    Task<bool> IWorkflowStore.RequestCancelAsync(
        string workflowId,
        string? reason,
        DateTimeOffset requestedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_runs.TryGetValue(workflowId, out var stored) || stored.Run.FinishedAt is not null)
            {
                return Task.FromResult(false);
            }

            if (stored.Run.CancelRequestedAt is null)
            {
                RequestCancel(stored, reason, requestedAt);
                RequestCancelOfChildren(workflowId, reason, requestedAt);
            }

            return Task.FromResult(true);
        }
    }

    /// <inheritdoc />
    Task<int> IWorkflowStore.PublishEventAsync(WorkflowEvent workflowEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowEvent);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(StoreAndWake(workflowEvent));
        }
    }

    /// <inheritdoc />
    Task<WorkflowEvent?> IWorkflowStore.FindEventAsync(
        string workflowId,
        string eventName,
        string correlationKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        ArgumentNullException.ThrowIfNull(eventName);
        ArgumentNullException.ThrowIfNull(correlationKey);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(
                _runs.TryGetValue(workflowId, out var stored) ? FindMatch(stored, eventName, correlationKey) : null);
        }
    }

    /// <inheritdoc />
    Task<int> IWorkflowStore.DeleteFinishedRunsAsync(DateTimeOffset finishedBefore, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var expired = _runs.Values
                .Where(stored => stored.Run.FinishedAt < finishedBefore && !HasUnfinishedParent(stored.Run))
                .OrderBy(stored => stored.Run.FinishedAt)
                .Take(maxCount)
                .Select(stored => stored.Run.Id)
                .ToList();
            foreach (var workflowId in expired)
            {
                _runs.Remove(workflowId);
            }

            return Task.FromResult(expired.Count);
        }
    }

    /// <inheritdoc />
    Task<int> IWorkflowStore.DeleteEventsAsync(DateTimeOffset publishedBefore, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var before = _runs.Values
                .Where(stored => stored.Run.FinishedAt is null)
                .Select(stored => stored.Run.CreatedAt)
                .Append(publishedBefore)
                .Min();
            var expired = _events
                .Where(workflowEvent => workflowEvent.PublishedAt < before)
                .OrderBy(workflowEvent => workflowEvent.PublishedAt)
                .Take(maxCount)
                .ToHashSet();
            _events.RemoveAll(expired.Contains);
            return Task.FromResult(expired.Count);
        }
    }

    /// <inheritdoc />
    Task<bool> IWorkflowStore.DeleteRunAsync(string workflowId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_runs.TryGetValue(workflowId, out var stored))
            {
                return Task.FromResult(false);
            }

            if (HasUnfinishedParent(stored.Run))
            {
                throw ParentUnfinished(stored.Run);
            }

            var tree = new List<WorkflowRun>();
            var parents = new Queue<WorkflowRun>([stored.Run]);
            while (parents.TryDequeue(out var parent))
            {
                if (parent.FinishedAt is null)
                {
                    throw Unfinished(workflowId, parent);
                }

                tree.Add(parent);
                foreach (var child in _runs.Values.Where(candidate => candidate.Run.ParentWorkflowId == parent.Id))
                {
                    parents.Enqueue(child.Run);
                }
            }

            foreach (var run in tree)
            {
                _runs.Remove(run.Id);
            }

            return Task.FromResult(true);
        }
    }

    private static bool IsDue(WorkflowRun run, DateTimeOffset now) =>
        run.Status is WorkflowStatus.Pending or WorkflowStatus.Parked
        && run.WakeAt <= now
        && (run.Lease is null || run.Lease.ExpiresAt <= now);

    private static bool IsWaitingFor(StoredRun stored, WorkflowEvent workflowEvent) =>
        stored.Run.Status == WorkflowStatus.Parked
        && stored.Waits.Any(wait =>
            wait.EventName == workflowEvent.EventName && wait.CorrelationKey == workflowEvent.CorrelationKey);

    private static DateTimeOffset Earliest(DateTimeOffset? first, DateTimeOffset second) =>
        first is { } value && value < second ? value : second;

    private static DateTimeOffset Latest(DateTimeOffset first, DateTimeOffset second) => first > second ? first : second;

    private void Finish(StoredRun stored, Func<WorkflowRun, WorkflowRun> finish)
    {
        stored.Run = finish(stored.Run with { WakeAt = null, Lease = null });
        stored.Waits = [];
        if (stored.Run is { ParentWorkflowId: { } parentId, FinishedAt: { } finishedAt })
        {
            // The clock of the instance that finished the child can be behind the clock of the one that created the
            // parent, and an event with an earlier time than its run never matches.
            var publishedAt = _runs.TryGetValue(parentId, out var parent) ? Latest(finishedAt, parent.Run.CreatedAt) : finishedAt;
            StoreAndWake(WorkflowEvent.ForFinishedChild(stored.Run.Id, publishedAt));
        }
    }

    private static void RequestCancel(StoredRun stored, string? reason, DateTimeOffset requestedAt) =>
        stored.Run = stored.Run with
        {
            CancelRequestedAt = requestedAt,
            CancelReason = reason,
            WakeAt = Earliest(stored.Run.WakeAt, requestedAt),
        };

    // A child that has a cancel request of its own already passed it on to its children, and a child that it started
    // after that request, such as one that cleans up, must not be canceled by its parent's request.
    private void RequestCancelOfChildren(string workflowId, string? reason, DateTimeOffset requestedAt)
    {
        var parents = new Queue<string>([workflowId]);
        while (parents.TryDequeue(out var parentId))
        {
            var children = _runs.Values.Where(stored =>
                stored.Run.ParentWorkflowId == parentId
                && stored.Run.FinishedAt is null
                && stored.Run.CancelRequestedAt is null);
            foreach (var child in children)
            {
                RequestCancel(child, reason, requestedAt);
                parents.Enqueue(child.Run.Id);
            }
        }
    }

    private int StoreAndWake(WorkflowEvent workflowEvent)
    {
        if (_events.Exists(stored => stored.Id == workflowEvent.Id))
        {
            return 0;
        }

        // A run that waits exists already, so an event with an earlier time than the run comes from a slower clock. The
        // event gets the run's time, because the run finds only events that are not older than itself.
        var waiting = _runs.Values.Where(stored => IsWaitingFor(stored, workflowEvent)).ToList();
        var publishedAt = waiting.Aggregate(
            workflowEvent.PublishedAt,
            static (latest, stored) => Latest(latest, stored.Run.CreatedAt));
        _events.Add(workflowEvent with { PublishedAt = publishedAt });
        foreach (var stored in waiting)
        {
            stored.Run = stored.Run with { WakeAt = Earliest(stored.Run.WakeAt, workflowEvent.PublishedAt) };
        }

        return waiting.Count;
    }

    private WorkflowEvent? FindMatch(StoredRun stored, string eventName, string correlationKey)
    {
        var taken = stored.Journal.Values.Select(entry => entry.EventId).OfType<Guid>().ToHashSet();
        return _events
            .Where(candidate =>
                candidate.EventName == eventName
                && candidate.CorrelationKey == correlationKey
                && candidate.PublishedAt >= stored.Run.CreatedAt
                && !taken.Contains(candidate.Id))
            .OrderBy(candidate => candidate.PublishedAt)
            .FirstOrDefault();
    }

    private static InvalidOperationException Unfinished(string workflowId, WorkflowRun run) => new(
        run.Id == workflowId
            ? $"Workflow run '{workflowId}' is {run.Status}, not finished, so it cannot be deleted. Cancel it, and delete it after it ends."
            : $"Workflow run '{workflowId}' cannot be deleted, because its child run '{run.Id}' is {run.Status}, not finished.");

    private static InvalidOperationException ParentUnfinished(WorkflowRun run) => new(
        $"Workflow run '{run.Id}' cannot be deleted, because its parent run '{run.ParentWorkflowId}' is unfinished and may still read its result.");

    private bool HasUnfinishedParent(WorkflowRun run) =>
        run.ParentWorkflowId is { } parentId
        && _runs.TryGetValue(parentId, out var parent)
        && parent.Run.FinishedAt is null;

    private StoredRun? FindCurrent(WorkflowLease lease) =>
        _runs.TryGetValue(lease.WorkflowId, out var stored) && stored.Run.Lease?.Id == lease.Id ? stored : null;

    private StoredRun GetCurrent(WorkflowLease lease) => FindCurrent(lease) ?? throw new LeaseLostException(lease);

    private void ThrowIfCrash(string operationName, CrashPoint point)
    {
        var trigger = _crashTriggers.Find(candidate => candidate.OperationName == operationName && candidate.Point == point);
        if (trigger is null)
        {
            return;
        }

        _crashTriggers.Remove(trigger);
        throw new SimulatedCrashException($"Simulated crash {point} of the journal entry '{operationName}'.");
    }
}
