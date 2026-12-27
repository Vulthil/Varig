using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Varig.EntityFrameworkCore.Rows;
using Varig.Storage;

namespace Varig.EntityFrameworkCore;

internal sealed class EntityFrameworkWorkflowStore<TDbContext>(
    IServiceScopeFactory scopeFactory,
    IRunPickupQuery? pickupQuery,
    IDueRunNotification? dueRunNotification,
    ITransactionRollbackDetector? transactionRollbackDetector,
    INewestRunNumberQuery? newestRunNumberQuery)
    : IWorkflowStore, IDisposable
    where TDbContext : DbContext
{
    // The database aborts one of two transactions that conflict, such as a park and a publish that each read what the
    // other writes. The aborted one runs again and then sees the other one's write. The limit only stops a loop that a
    // database which always aborts would cause.
    private const int MaxTransactionAttempts = 100;

    private readonly TransactionRetryTurn _retryTurn = new();
    private RunTableIdentifiers? _runTable;

    public async Task<WorkflowRun> CreateRunAsync(WorkflowRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        try
        {
            return await InTransactionAsync(
                    IsolationLevel.ReadCommitted,
                    context => InsertRunAsync(context, run, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Another client created a run with the same id between the check and the insert.
            var winner = await ExecuteAsync(context => FindRunAsync(context, run.Id, cancellationToken)).ConfigureAwait(false);
            if (winner is null)
            {
                throw;
            }

            return winner;
        }
    }

    public Task<WorkflowRun?> GetRunAsync(string workflowId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        return ExecuteAsync(context => FindRunAsync(context, workflowId, cancellationToken));
    }

    public Task<IReadOnlyList<WorkflowRun>> AcquireDueRunsAsync(
        string owner,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        int maxCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var at = now.ToUniversalTime();
        var expiresAt = at + leaseDuration;
        if (pickupQuery is null)
        {
            return ExecuteAsync(context =>
                LeaseAsync(context, SelectDueRunIds(context, at, maxCount), owner, at, expiresAt, cancellationToken));
        }

        // The pickup query's row locks last until the transaction ends, so the leases are written inside it.
        return InTransactionAsync(
            IsolationLevel.ReadCommitted,
            context => LeaseAsync(
                context,
                SelectLockedDueRunIds(context, pickupQuery, at, maxCount),
                owner,
                at,
                expiresAt,
                cancellationToken),
            cancellationToken);
    }

    public Task<WorkflowLease?> RenewLeaseAsync(WorkflowLease lease, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var newExpiry = expiresAt.ToUniversalTime();
        return ExecuteAsync<WorkflowLease?>(async context =>
        {
            var updated = await CurrentRun(context, lease)
                .ExecuteUpdateAsync(set => set.SetProperty(run => run.LeaseExpiresAt, newExpiry), cancellationToken)
                .ConfigureAwait(false);
            return updated == 1 ? lease with { ExpiresAt = newExpiry } : null;
        });
    }

    public Task ReleaseLeaseAsync(WorkflowLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return InTransactionAsync(
            IsolationLevel.ReadCommitted,
            async context =>
            {
                var released = await CurrentRun(context, lease).ExecuteUpdateAsync(ClearLease, cancellationToken).ConfigureAwait(false);
                if (released == 1)
                {
                    await NotifyAsync(context, cancellationToken).ConfigureAwait(false);
                }

                return released;
            },
            cancellationToken);
    }

    public Task<IReadOnlyList<JournalEntry>> GetJournalAsync(string workflowId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        return ExecuteAsync<IReadOnlyList<JournalEntry>>(async context =>
        {
            var rows = await context.Set<JournalEntryRow>()
                .AsNoTracking()
                .Where(entry => entry.WorkflowId == workflowId)
                .OrderBy(entry => entry.StartedAt)
                .ThenBy(entry => entry.Name)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return [.. rows.Select(row => row.ToEntry())];
        });
    }

    public Task SaveJournalEntryAsync(WorkflowLease lease, JournalEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(entry);
        return InTransactionAsync(
            IsolationLevel.ReadCommitted,
            async context =>
            {
                await FenceAsync(context, lease, cancellationToken).ConfigureAwait(false);
                await TrackJournalEntryAsync(context, lease.WorkflowId, entry, cancellationToken).ConfigureAwait(false);
                return await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);
    }

    public Task SaveMessageAsync(WorkflowLease lease, JournalEntry entry, OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(message);
        return InTransactionAsync(
            IsolationLevel.ReadCommitted,
            async context =>
            {
                await FenceAsync(context, lease, cancellationToken).ConfigureAwait(false);
                await TrackJournalEntryAsync(context, lease.WorkflowId, entry, cancellationToken).ConfigureAwait(false);
                var messageId = message.Id;
                if (!await context.Set<OutboxMessageRow>().AnyAsync(saved => saved.Id == messageId, cancellationToken).ConfigureAwait(false))
                {
                    context.Add(OutboxMessageRow.From(message));
                }

                return await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);
    }

    public Task<IReadOnlyList<OutboxMessage>> AcquireDueMessagesAsync(
        string owner,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        int maxCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var at = now.ToUniversalTime();
        var expiresAt = at + leaseDuration;
        return ExecuteAsync(context => LeaseMessagesAsync(context, owner, at, expiresAt, maxCount, cancellationToken));
    }

    public Task CompleteMessageAsync(MessageLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var messageId = lease.MessageId;
        return ExecuteAsync(context => context.Set<OutboxMessageRow>()
            .Where(message => message.Id == messageId)
            .ExecuteDeleteAsync(cancellationToken));
    }

    public Task RetryMessageAsync(MessageLease lease, DateTimeOffset dueAt, string error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(error);
        var messageId = lease.MessageId;
        var leaseId = lease.Id;
        var nextDueAt = dueAt.ToUniversalTime();
        return ExecuteAsync(context => context.Set<OutboxMessageRow>()
            .Where(message => message.Id == messageId && message.LeaseId == leaseId)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(message => message.DueAt, nextDueAt)
                    .SetProperty(message => message.Attempts, message => message.Attempts + 1)
                    .SetProperty(message => message.LastError, error)
                    .SetProperty(message => message.LeaseId, (Guid?)null)
                    .SetProperty(message => message.LeaseOwner, (string?)null)
                    .SetProperty(message => message.LeaseExpiresAt, (DateTimeOffset?)null),
                cancellationToken));
    }

    public Task ParkRunAsync(
        WorkflowLease lease,
        DateTimeOffset? wakeAt,
        IReadOnlyList<EventWait> waits,
        bool wakeOnCancel,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(waits);
        var wake = wakeAt?.ToUniversalTime();

        // A park reads the stored events and writes the waits; a publish writes an event and reads the waits. As
        // serializable transactions, two that overlap cannot both miss the other's write: the database aborts one. A
        // park and a cancel request read and write the run's row, so they cannot miss each other either.
        return InTransactionAsync(
            IsolationLevel.Serializable,
            async context =>
            {
                var run = await CurrentRun(context, lease).AsTracking().FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
                    ?? throw new LeaseLostException(lease);
                await context.Set<EventWaitRow>()
                    .Where(wait => wait.WorkflowId == run.Id)
                    .ExecuteDeleteAsync(cancellationToken)
                    .ConfigureAwait(false);
                context.AddRange(waits.Select(wait => EventWaitRow.From(run.Id, wait)));
                var earliestEvent = await FindEarliestEventAsync(context, run.Id, waits, cancellationToken).ConfigureAwait(false);
                var cancelRequestedAt = wakeOnCancel ? run.CancelRequestedAt : null;
                run.Status = WorkflowStatus.Parked;
                run.WakeAt = Earliest(Earliest(wake, earliestEvent), cancelRequestedAt);
                run.LeaseId = null;
                run.LeaseOwner = null;
                run.LeaseExpiresAt = null;
                var saved = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                // A stored event that matches a wait, or a cancel request, makes the run due at once.
                if (earliestEvent is not null || cancelRequestedAt is not null)
                {
                    await NotifyAsync(context, cancellationToken).ConfigureAwait(false);
                }

                return saved;
            },
            cancellationToken);
    }

    public Task CompleteRunAsync(WorkflowLease lease, string result, DateTimeOffset finishedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(result);
        var finished = finishedAt.ToUniversalTime();
        return FinishAsync(
            lease,
            finished,
            set => set
                .SetProperty(run => run.Status, WorkflowStatus.Completed)
                .SetProperty(run => run.Result, result)
                .SetProperty(run => run.FinishedAt, finished),
            cancelChildren: false,
            cancellationToken);
    }

    public Task FailRunAsync(WorkflowLease lease, WorkflowError error, DateTimeOffset finishedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(error);
        var finished = finishedAt.ToUniversalTime();
        return FinishAsync(
            lease,
            finished,
            set => set
                .SetProperty(run => run.Status, WorkflowStatus.Failed)
                .SetProperty(run => run.ErrorType, error.Type)
                .SetProperty(run => run.ErrorMessage, error.Message)
                .SetProperty(run => run.ErrorStackTrace, error.StackTrace)
                .SetProperty(run => run.FinishedAt, finished),
            cancelChildren: false,
            cancellationToken);
    }

    public Task CancelRunAsync(WorkflowLease lease, WorkflowError error, DateTimeOffset finishedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(error);
        var finished = finishedAt.ToUniversalTime();
        return FinishAsync(
            lease,
            finished,
            set => set
                .SetProperty(run => run.Status, WorkflowStatus.Canceled)
                .SetProperty(run => run.ErrorType, error.Type)
                .SetProperty(run => run.ErrorMessage, error.Message)
                .SetProperty(run => run.ErrorStackTrace, error.StackTrace)
                .SetProperty(run => run.FinishedAt, finished),
            cancelChildren: true,
            cancellationToken);
    }

    public Task<int> DeleteFinishedRunsAsync(DateTimeOffset finishedBefore, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        var before = finishedBefore.ToUniversalTime();
        return ExecuteAsync(async context =>
        {
            var runs = context.Set<WorkflowRunRow>();
            var expired = await runs
                .Where(run => run.FinishedAt < before
                    && (run.ParentWorkflowId == null
                        || !runs.Any(parent => parent.Id == run.ParentWorkflowId && parent.FinishedAt == null)))
                .OrderBy(run => run.FinishedAt)
                .Take(maxCount)
                .Select(run => run.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return await DeleteRunsAsync(context, expired, cancellationToken).ConfigureAwait(false);
        });
    }

    public Task<int> DeleteEventsAsync(DateTimeOffset publishedBefore, int maxCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        var latest = publishedBefore.ToUniversalTime();
        return ExecuteAsync(async context =>
        {
            var oldestUnfinished = await context.Set<WorkflowRunRow>()
                .Where(run => run.FinishedAt == null)
                .GroupBy(_ => 1)
                .Select(unfinished => new
                {
                    CreatedAt = unfinished.Min(run => run.CreatedAt),
                    Number = unfinished.Min(run => run.Number),
                })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            var before = Earliest(oldestUnfinished?.CreatedAt, latest);
            var oldestNumber = oldestUnfinished?.Number ?? long.MaxValue;
            var events = context.Set<WorkflowEventRow>();
            var expired = await events
                .Where(workflowEvent => workflowEvent.PublishedAt < before
                    && (workflowEvent.NewestRunNumber == null || workflowEvent.NewestRunNumber < oldestNumber))
                .OrderBy(workflowEvent => workflowEvent.PublishedAt)
                .Take(maxCount)
                .Select(workflowEvent => workflowEvent.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return expired.Count == 0
                ? 0
                : await events.Where(workflowEvent => expired.Contains(workflowEvent.Id))
                    .ExecuteDeleteAsync(cancellationToken)
                    .ConfigureAwait(false);
        });
    }

    public Task<bool> DeleteRunAsync(string workflowId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        return ExecuteAsync(async context =>
        {
            var runs = context.Set<WorkflowRunRow>();
            var run = await runs.FirstOrDefaultAsync(candidate => candidate.Id == workflowId, cancellationToken).ConfigureAwait(false);
            if (run is null)
            {
                return false;
            }

            if (run.ParentWorkflowId is { } parentId
                && await runs.AnyAsync(parent => parent.Id == parentId && parent.FinishedAt == null, cancellationToken).ConfigureAwait(false))
            {
                throw ParentUnfinished(workflowId, parentId);
            }

            // Every run of the tree is finished, so none of them starts a child while the tree is read and deleted.
            List<string> tree = [];
            List<WorkflowRunRow> level = [run];
            while (level.Count > 0)
            {
                if (level.Find(candidate => candidate.FinishedAt is null) is { } unfinished)
                {
                    throw Unfinished(workflowId, unfinished);
                }

                var parentIds = level.ConvertAll(candidate => candidate.Id);
                tree.AddRange(parentIds);
                level = await runs
                    .Where(candidate => candidate.ParentWorkflowId != null && parentIds.Contains(candidate.ParentWorkflowId))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            await DeleteRunsAsync(context, tree, cancellationToken).ConfigureAwait(false);
            return true;
        });
    }

    public Task<bool> RequestCancelAsync(
        string workflowId,
        string? reason,
        DateTimeOffset requestedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        var at = requestedAt.ToUniversalTime();

        // A cancel request reads and writes the rows of the run and its children, which their parks read and write,
        // so a request and a park cannot miss each other as serializable transactions.
        return InTransactionAsync(
            IsolationLevel.Serializable,
            async context =>
            {
                var run = await context.Set<WorkflowRunRow>()
                    .AsTracking()
                    .FirstOrDefaultAsync(candidate => candidate.Id == workflowId, cancellationToken)
                    .ConfigureAwait(false);
                if (run is null || run.FinishedAt is not null)
                {
                    return false;
                }

                if (run.CancelRequestedAt is null)
                {
                    RequestCancel(run, reason, at);
                    await RequestCancelOfChildrenAsync(context, workflowId, reason, at, cancellationToken).ConfigureAwait(false);
                    await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await NotifyAsync(context, cancellationToken).ConfigureAwait(false);
                }

                return true;
            },
            cancellationToken);
    }

    public async Task<int> PublishEventAsync(WorkflowEvent workflowEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowEvent);

        // A serializable transaction that looks for the id conflicts with every other publish, because new ids are next
        // to each other in the index. The check runs before the transaction, and the primary key stops a publish of the
        // same id that comes in between.
        if (await ExecuteAsync(context => EventExistsAsync(context, workflowEvent.Id, cancellationToken)).ConfigureAwait(false))
        {
            return 0;
        }

        // Every run that is stored before this publish starts has a number up to the newest one, whatever the clocks of
        // the instances say.
        var newestRunNumber = await ExecuteAsync(context => ReadNewestRunNumberAsync(context, cancellationToken)).ConfigureAwait(false);
        try
        {
            return await InTransactionAsync(
                    IsolationLevel.Serializable,
                    context => StoreAndWakeAsync(context, workflowEvent, newestRunNumber, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Another publish stored an event with the same id between this one's check and its insert.
            if (!await ExecuteAsync(context => EventExistsAsync(context, workflowEvent.Id, cancellationToken)).ConfigureAwait(false))
            {
                throw;
            }

            return 0;
        }
    }

    public Task<WorkflowEvent?> FindEventAsync(
        string workflowId,
        string eventName,
        string correlationKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        ArgumentNullException.ThrowIfNull(eventName);
        ArgumentNullException.ThrowIfNull(correlationKey);
        return ExecuteAsync(async context =>
        {
            var row = await MatchingEvents(context, workflowId, eventName, correlationKey)
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            return row?.ToEvent();
        });
    }

    public void Dispose() => _retryTurn.Dispose();

    private static Expression<Func<WorkflowRunRow, bool>> IsDue(DateTimeOffset now) =>
        run => (run.Status == WorkflowStatus.Pending || run.Status == WorkflowStatus.Parked)
            && run.WakeAt <= now
            && (run.LeaseExpiresAt == null || run.LeaseExpiresAt <= now);

    private static IQueryable<string> SelectDueRunIds(TDbContext context, DateTimeOffset now, int maxCount) =>
        context.Set<WorkflowRunRow>()
            .Where(IsDue(now))
            .OrderBy(run => run.WakeAt)
            .ThenBy(run => run.CreatedAt)
            .Take(maxCount)
            .Select(run => run.Id);

    private static async Task<IReadOnlyList<WorkflowRun>> LeaseAsync(
        TDbContext context,
        IQueryable<string> candidates,
        string owner,
        DateTimeOffset now,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken)
    {
        var candidateIds = await candidates.ToListAsync(cancellationToken).ConfigureAwait(false);
        var leasedIds = new List<string>(candidateIds.Count);
        foreach (var workflowId in candidateIds)
        {
            var leaseId = Guid.NewGuid();

            // Another instance may have leased the run since the candidates were selected. The update checks again
            // that the run is due, so only one instance's update changes the row.
            var updated = await context.Set<WorkflowRunRow>()
                .Where(run => run.Id == workflowId)
                .Where(IsDue(now))
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(run => run.LeaseId, leaseId)
                        .SetProperty(run => run.LeaseOwner, owner)
                        .SetProperty(run => run.LeaseExpiresAt, expiresAt),
                    cancellationToken)
                .ConfigureAwait(false);
            if (updated == 1)
            {
                leasedIds.Add(workflowId);
            }
        }

        if (leasedIds.Count == 0)
        {
            return [];
        }

        var rows = await context.Set<WorkflowRunRow>()
            .AsNoTracking()
            .Where(run => leasedIds.Contains(run.Id))
            .OrderBy(run => run.WakeAt)
            .ThenBy(run => run.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(row => row.ToRun())];
    }

    private static Expression<Func<OutboxMessageRow, bool>> IsMessageDue(DateTimeOffset now) =>
        message => message.DueAt <= now && (message.LeaseExpiresAt == null || message.LeaseExpiresAt <= now);

    private static async Task<IReadOnlyList<OutboxMessage>> LeaseMessagesAsync(
        TDbContext context,
        string owner,
        DateTimeOffset now,
        DateTimeOffset expiresAt,
        int maxCount,
        CancellationToken cancellationToken)
    {
        var candidateIds = await context.Set<OutboxMessageRow>()
            .Where(IsMessageDue(now))
            .OrderBy(message => message.DueAt)
            .ThenBy(message => message.CreatedAt)
            .Take(maxCount)
            .Select(message => message.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var leasedIds = new List<string>(candidateIds.Count);
        foreach (var messageId in candidateIds)
        {
            var leaseId = Guid.NewGuid();

            // Another relay may have leased the message since the candidates were selected. The update checks again
            // that the message is due, so only one relay's update changes the row.
            var updated = await context.Set<OutboxMessageRow>()
                .Where(message => message.Id == messageId)
                .Where(IsMessageDue(now))
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(message => message.LeaseId, leaseId)
                        .SetProperty(message => message.LeaseOwner, owner)
                        .SetProperty(message => message.LeaseExpiresAt, expiresAt),
                    cancellationToken)
                .ConfigureAwait(false);
            if (updated == 1)
            {
                leasedIds.Add(messageId);
            }
        }

        if (leasedIds.Count == 0)
        {
            return [];
        }

        var rows = await context.Set<OutboxMessageRow>()
            .AsNoTracking()
            .Where(message => leasedIds.Contains(message.Id))
            .OrderBy(message => message.DueAt)
            .ThenBy(message => message.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(row => row.ToMessage())];
    }

    private static async Task TrackJournalEntryAsync(
        TDbContext context,
        string workflowId,
        JournalEntry entry,
        CancellationToken cancellationToken)
    {
        var row = await context.Set<JournalEntryRow>()
            .AsTracking()
            .FirstOrDefaultAsync(saved => saved.WorkflowId == workflowId && saved.Name == entry.Name, cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            context.Add(JournalEntryRow.From(workflowId, entry));
        }
        else
        {
            row.CopyFrom(entry);
        }
    }

    private static IQueryable<WorkflowRunRow> CurrentRun(TDbContext context, WorkflowLease lease)
    {
        var workflowId = lease.WorkflowId;
        var leaseId = lease.Id;
        return context.Set<WorkflowRunRow>().Where(run => run.Id == workflowId && run.LeaseId == leaseId);
    }

    private static async Task FenceAsync(TDbContext context, WorkflowLease lease, CancellationToken cancellationToken)
    {
        // The update locks the run's row until the transaction ends, so no instance can take the lease between this
        // check and the write it guards.
        var updated = await CurrentRun(context, lease)
            .ExecuteUpdateAsync(set => set.SetProperty(run => run.LeaseId, run => run.LeaseId), cancellationToken)
            .ConfigureAwait(false);
        if (updated == 0)
        {
            throw new LeaseLostException(lease);
        }
    }

    private static void ClearLease(UpdateSettersBuilder<WorkflowRunRow> set) => set
        .SetProperty(run => run.LeaseId, (Guid?)null)
        .SetProperty(run => run.LeaseOwner, (string?)null)
        .SetProperty(run => run.LeaseExpiresAt, (DateTimeOffset?)null);

    // The number tells that the run existed when the event was published, also when the event comes from a slower clock.
    // The times find an event from between the creation of a run and its save, such as a run that the application
    // starts later, and an event without a number: an older Varig published it, or a child that finished.
    private static IQueryable<WorkflowEventRow> MatchingEvents(
        TDbContext context,
        string workflowId,
        string eventName,
        string correlationKey)
    {
        var runs = context.Set<WorkflowRunRow>();
        var journal = context.Set<JournalEntryRow>();
        return context.Set<WorkflowEventRow>()
            .Where(workflowEvent => workflowEvent.EventName == eventName
                && workflowEvent.CorrelationKey == correlationKey
                && runs.Any(run => run.Id == workflowId
                    && (run.Number <= workflowEvent.NewestRunNumber || run.CreatedAt <= workflowEvent.PublishedAt))
                && !journal.Any(entry => entry.WorkflowId == workflowId && entry.EventId == workflowEvent.Id))
            .OrderBy(workflowEvent => workflowEvent.PublishedAt)
            .ThenBy(workflowEvent => workflowEvent.Id);
    }

    private static async Task<DateTimeOffset?> FindEarliestEventAsync(
        TDbContext context,
        string workflowId,
        IReadOnlyList<EventWait> waits,
        CancellationToken cancellationToken)
    {
        DateTimeOffset? earliest = null;
        foreach (var wait in waits)
        {
            var publishedAt = await MatchingEvents(context, workflowId, wait.EventName, wait.CorrelationKey)
                .Select(workflowEvent => (DateTimeOffset?)workflowEvent.PublishedAt)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            earliest = Earliest(earliest, publishedAt);
        }

        return earliest;
    }

    private static DateTimeOffset? Earliest(DateTimeOffset? first, DateTimeOffset? second)
    {
        if (first is null)
        {
            return second;
        }

        return second < first ? second : first;
    }

    private static DateTimeOffset Latest(DateTimeOffset first, DateTimeOffset second) => first > second ? first : second;

    private static Task<bool> EventExistsAsync(TDbContext context, Guid eventId, CancellationToken cancellationToken) =>
        context.Set<WorkflowEventRow>().AnyAsync(workflowEvent => workflowEvent.Id == eventId, cancellationToken);

    private async Task<long?> ReadNewestRunNumberAsync(TDbContext context, CancellationToken cancellationToken)
    {
        if (newestRunNumberQuery is null)
        {
            return await context.Set<WorkflowRunRow>().MaxAsync(run => (long?)run.Number, cancellationToken).ConfigureAwait(false);
        }

        _runTable ??= ResolveRunTable(context);
        return await context.Database
            .SqlQuery<long?>(newestRunNumberQuery.CreateQuery(_runTable))
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<int> StoreAndWakeAsync(
        TDbContext context,
        WorkflowEvent workflowEvent,
        long? newestRunNumber,
        CancellationToken cancellationToken)
    {
        var row = WorkflowEventRow.From(workflowEvent, newestRunNumber);
        context.Add(row);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var publishedAt = row.PublishedAt;
        var eventName = row.EventName;
        var correlationKey = row.CorrelationKey;

        // In one query with the waits, the database may read every run, and the publish then conflicts with every park.
        var waitingIds = await context.Set<EventWaitRow>()
            .Where(wait => wait.EventName == eventName && wait.CorrelationKey == correlationKey)
            .Select(wait => wait.WorkflowId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (waitingIds.Count == 0)
        {
            return 0;
        }

        var waiting = context.Set<WorkflowRunRow>()
            .Where(run => waitingIds.Contains(run.Id) && run.Status == WorkflowStatus.Parked);
        var woken = await waiting
            .ExecuteUpdateAsync(
                set => set.SetProperty(
                    run => run.WakeAt,
                    run => run.WakeAt == null || run.WakeAt > publishedAt ? publishedAt : run.WakeAt),
                cancellationToken)
            .ConfigureAwait(false);
        if (woken > 0)
        {
            // The event's number was read before this transaction, so it can be lower than the number of a run that was
            // stored since. An instance with an older Varig looks only at the times. The event therefore gets the time
            // of the newest run that waits, so that every run that it wakes also finds it.
            var newestRun = await waiting.MaxAsync(run => run.CreatedAt, cancellationToken).ConfigureAwait(false);
            row.PublishedAt = Latest(publishedAt, newestRun);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await NotifyAsync(context, cancellationToken).ConfigureAwait(false);
        }

        return woken;
    }

    // SQLSTATE class 40 is "transaction rollback": a serialization failure or a deadlock. The database rolled the
    // transaction back, so running it again is safe.
    private static bool HasRollbackSqlState(DbException exception) =>
        exception.SqlState is { } sqlState && sqlState.StartsWith("40", StringComparison.Ordinal);

    private bool IsTransactionRollback(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException databaseException
                && (HasRollbackSqlState(databaseException) || transactionRollbackDetector?.IsRolledBack(databaseException) == true))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<T> RunTransactionAsync<T>(
        TDbContext context,
        IsolationLevel isolationLevel,
        Func<TDbContext, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        // An execution strategy that retries runs this again after a failed attempt, which may have tracked rows.
        context.ChangeTracker.Clear();
        var attempt = 0;
        while (true)
        {
            attempt++;
            try
            {
                return attempt == 1
                    ? await RunAttemptAsync(context, isolationLevel, operation, cancellationToken).ConfigureAwait(false)
                    : await _retryTurn
                        .RunAsync(
                            attempt - 1,
                            () => RunAttemptAsync(context, isolationLevel, operation, cancellationToken),
                            cancellationToken)
                        .ConfigureAwait(false);
            }
            catch (Exception exception) when (attempt < MaxTransactionAttempts && IsTransactionRollback(exception))
            {
                context.ChangeTracker.Clear();
            }
        }
    }

    private static async Task<T> RunAttemptAsync<T>(
        TDbContext context,
        IsolationLevel isolationLevel,
        Func<TDbContext, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        var transaction = await context.Database.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            var result = await operation(context).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
    }

    private static RunTableIdentifiers ResolveRunTable(TDbContext context)
    {
        var entityType = context.Model.FindEntityType(typeof(WorkflowRunRow))!;
        var table = StoreObjectIdentifier.Table(entityType.GetTableName()!, entityType.GetSchema());
        var sql = context.GetService<ISqlGenerationHelper>();
        string Column(string propertyName) =>
            sql.DelimitIdentifier(entityType.FindProperty(propertyName)!.GetColumnName(table)!);

        return new RunTableIdentifiers
        {
            Table = sql.DelimitIdentifier(table.Name, table.Schema),
            WakeAt = Column(nameof(WorkflowRunRow.WakeAt)),
            LeaseExpiresAt = Column(nameof(WorkflowRunRow.LeaseExpiresAt)),
            CreatedAt = Column(nameof(WorkflowRunRow.CreatedAt)),
            Number = Column(nameof(WorkflowRunRow.Number)),
        };
    }

    // The journal entries and the waits of a run go with it, by the cascade of their foreign keys. A run that was deleted
    // and started again under the same id after the read is unfinished, so the delete keeps it.
    private static async Task<int> DeleteRunsAsync(TDbContext context, List<string> workflowIds, CancellationToken cancellationToken) =>
        workflowIds.Count == 0
            ? 0
            : await context.Set<WorkflowRunRow>()
                .Where(run => workflowIds.Contains(run.Id) && run.FinishedAt != null)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

    private static InvalidOperationException Unfinished(string workflowId, WorkflowRunRow run) => new(
        run.Id == workflowId
            ? $"Workflow run '{workflowId}' is {run.Status}, not finished, so it cannot be deleted. Cancel it, and delete it after it ends."
            : $"Workflow run '{workflowId}' cannot be deleted, because its child run '{run.Id}' is {run.Status}, not finished.");

    private static InvalidOperationException ParentUnfinished(string workflowId, string parentWorkflowId) => new(
        $"Workflow run '{workflowId}' cannot be deleted, because its parent run '{parentWorkflowId}' is unfinished and may still read its result.");

    private static void RequestCancel(WorkflowRunRow run, string? reason, DateTimeOffset requestedAt)
    {
        run.CancelRequestedAt = requestedAt;
        run.CancelReason = reason;
        run.WakeAt = Earliest(run.WakeAt, requestedAt);
    }

    // A child that has a cancel request of its own already passed it on to its children, and a child that it started
    // after that request, such as one that cleans up, must not be canceled by its parent's request.
    private static async Task<int> RequestCancelOfChildrenAsync(
        TDbContext context,
        string workflowId,
        string? reason,
        DateTimeOffset requestedAt,
        CancellationToken cancellationToken)
    {
        var requested = 0;
        List<string> parentIds = [workflowId];
        while (parentIds.Count > 0)
        {
            var children = await context.Set<WorkflowRunRow>()
                .AsTracking()
                .Where(run => run.ParentWorkflowId != null
                    && parentIds.Contains(run.ParentWorkflowId)
                    && run.FinishedAt == null
                    && run.CancelRequestedAt == null)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var child in children)
            {
                RequestCancel(child, reason, requestedAt);
            }

            requested += children.Count;
            parentIds = [.. children.Select(child => child.Id)];
        }

        return requested;
    }

    private static async Task<WorkflowRun?> FindRunAsync(TDbContext context, string workflowId, CancellationToken cancellationToken)
    {
        var row = await context.Set<WorkflowRunRow>()
            .AsNoTracking()
            .FirstOrDefaultAsync(run => run.Id == workflowId, cancellationToken)
            .ConfigureAwait(false);
        return row?.ToRun();
    }

    private async Task<WorkflowRun> InsertRunAsync(TDbContext context, WorkflowRun run, CancellationToken cancellationToken)
    {
        if (await FindRunAsync(context, run.Id, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return existing;
        }

        context.Add(WorkflowRunRow.From(run));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await NotifyAsync(context, cancellationToken).ConfigureAwait(false);
        return run;
    }

    private async Task NotifyAsync(TDbContext context, CancellationToken cancellationToken)
    {
        if (dueRunNotification is not null)
        {
            await context.Database.ExecuteSqlAsync(dueRunNotification.CreateCommand(), cancellationToken).ConfigureAwait(false);
        }
    }

    private IQueryable<string> SelectLockedDueRunIds(
        TDbContext context,
        IRunPickupQuery query,
        DateTimeOffset now,
        int maxCount)
    {
        _runTable ??= ResolveRunTable(context);
        return context.Set<WorkflowRunRow>()
            .FromSql(query.CreateQuery(_runTable, now, maxCount))
            .Select(run => run.Id);
    }

    private async Task<int> FinishAsync(
        WorkflowLease lease,
        DateTimeOffset finishedAt,
        Action<UpdateSettersBuilder<WorkflowRunRow>> finish,
        bool cancelChildren,
        CancellationToken cancellationToken)
    {
        // A run's parent and creation time never change, so they can be read before the transaction, whose isolation
        // level depends on the parent.
        var workflowId = lease.WorkflowId;
        var parent = await ExecuteAsync(context =>
            {
                var runs = context.Set<WorkflowRunRow>();
                return runs
                    .Where(run => run.Id == workflowId && run.ParentWorkflowId != null)
                    .Select(run => new
                    {
                        CreatedAt = runs
                            .Where(candidate => candidate.Id == run.ParentWorkflowId)
                            .Select(candidate => (DateTimeOffset?)candidate.CreatedAt)
                            .FirstOrDefault(),
                    })
                    .FirstOrDefaultAsync(cancellationToken);
            })
            .ConfigureAwait(false);

        // A child's finish publishes the event that its parent's park reads, and a cancel requests the cancel of the
        // children that their parks read, so those finishes run serializable like any other publish or cancel request.
        var isolationLevel = parent is null && !cancelChildren ? IsolationLevel.ReadCommitted : IsolationLevel.Serializable;
        return await InTransactionAsync(
                isolationLevel,
                async context =>
                {
                    var deleted = await FinishInTransactionAsync(context, lease, finish, cancellationToken).ConfigureAwait(false);
                    if (cancelChildren)
                    {
                        await CancelChildrenAsync(context, workflowId, finishedAt, cancellationToken).ConfigureAwait(false);
                    }

                    if (parent is not null)
                    {
                        // The clock of the instance that finished the child can be behind the clock of the one that
                        // created the parent, and an event with an earlier time than its run never matches.
                        var publishedAt = Latest(finishedAt, parent.CreatedAt ?? finishedAt);
                        await StoreAndWakeAsync(
                                context,
                                WorkflowEvent.ForFinishedChild(workflowId, publishedAt),
                                newestRunNumber: null,
                                cancellationToken)
                            .ConfigureAwait(false);
                    }

                    return deleted;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task CancelChildrenAsync(
        TDbContext context,
        string workflowId,
        DateTimeOffset finishedAt,
        CancellationToken cancellationToken)
    {
        var reason = await context.Set<WorkflowRunRow>()
            .Where(run => run.Id == workflowId)
            .Select(run => run.CancelReason)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (await RequestCancelOfChildrenAsync(context, workflowId, reason, finishedAt, cancellationToken).ConfigureAwait(false) > 0)
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await NotifyAsync(context, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<int> FinishInTransactionAsync(
        TDbContext context,
        WorkflowLease lease,
        Action<UpdateSettersBuilder<WorkflowRunRow>> finish,
        CancellationToken cancellationToken)
    {
        var updated = await CurrentRun(context, lease)
            .ExecuteUpdateAsync(
                set =>
                {
                    finish(set);
                    set.SetProperty(run => run.WakeAt, (DateTimeOffset?)null);
                    ClearLease(set);
                },
                cancellationToken)
            .ConfigureAwait(false);
        if (updated == 0)
        {
            throw new LeaseLostException(lease);
        }

        var workflowId = lease.WorkflowId;
        return await context.Set<EventWaitRow>()
            .Where(wait => wait.WorkflowId == workflowId)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private Task<T> InTransactionAsync<T>(
        IsolationLevel isolationLevel,
        Func<TDbContext, Task<T>> operation,
        CancellationToken cancellationToken) =>
        ExecuteAsync(context => context.Database.CreateExecutionStrategy().ExecuteAsync(
            token => RunTransactionAsync(context, isolationLevel, operation, token),
            cancellationToken));

    private async Task<T> ExecuteAsync<T>(Func<TDbContext, Task<T>> operation)
    {
        var scope = scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var context = scope.ServiceProvider.GetRequiredService<TDbContext>();
            VarigMapping.EnsureMapped(context);
            return await operation(context).ConfigureAwait(false);
        }
    }
}
