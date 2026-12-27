using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>
/// Persists workflow runs, their journals, and the events that wake them. Storage providers implement it; workflow code
/// never uses it.
/// </summary>
/// <remarks>
/// <para>
/// The store contract is experimental (VARIG9001): a minor version of Varig can add or change a member when a feature
/// needs the store. Application code needs none of it. A store of your own suppresses VARIG9001 and passes the contract
/// tests of Varig's own stores, <c>tests/Shared/WorkflowStoreContractTests.cs</c> in the Varig repository, at every
/// update.
/// </para>
/// <para>
/// Every method is atomic. The engine passes the current time in, so a store never reads a clock and a test can
/// control time completely.
/// </para>
/// <para>
/// Only one engine instance executes a run at a time. It holds the run's <see cref="WorkflowLease"/>, and every write
/// for the run carries that lease: when the lease is no longer the run's current one, the write changes nothing and
/// throws <see cref="LeaseLostException"/>.
/// </para>
/// <para>
/// A run is due when its status is <see cref="WorkflowStatus.Pending"/> or <see cref="WorkflowStatus.Parked"/>, its
/// <see cref="WorkflowRun.WakeAt"/> has passed, and it has no lease or its lease has expired.
/// </para>
/// <para>
/// An event matches a run's wait when it has the wait's event name and correlation key, is not older than the run, and no
/// journal entry of the run took it yet (<see cref="JournalEntry.EventId"/>). An event is not older than a run when one
/// of these is true:
/// </para>
/// <list type="bullet">
/// <item><description>
/// The run was stored before the event was published. The store knows this from the order in which it saved the two, not
/// from their times: each instance stamps the times with its own clock, so an event can have an earlier time than a run
/// that exists already.
/// </description></item>
/// <item><description>
/// The event's <see cref="WorkflowEvent.PublishedAt"/> is at or after the run's <see cref="WorkflowRun.CreatedAt"/>. A run
/// can be created first and stored later, and it must find an event from in between.
/// </description></item>
/// </list>
/// <para>
/// <see cref="ParkRunAsync"/> and <see cref="PublishEventAsync"/> never miss each other: an event published while a
/// run parks either wakes the run or is found by the park.
/// </para>
/// <para>
/// <see cref="ParkRunAsync"/> and <see cref="RequestCancelAsync"/> never miss each other either: a cancel requested
/// while a run parks either wakes the run or is found by the park.
/// </para>
/// </remarks>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public interface IWorkflowStore
{
    /// <summary>Creates a run, unless a run with the same id exists.</summary>
    /// <param name="run">The new run, with status <see cref="WorkflowStatus.Pending"/>.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The stored run: the new one, or the existing one with the same id, unchanged.</returns>
    /// <remarks>The store keeps <see cref="WorkflowRun.ParentWorkflowId"/>, which marks a child run.</remarks>
    Task<WorkflowRun> CreateRunAsync(WorkflowRun run, CancellationToken cancellationToken);

    /// <summary>Gets a run by its id.</summary>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The run, or <see langword="null"/> when no run has the id.</returns>
    Task<WorkflowRun?> GetRunAsync(string workflowId, CancellationToken cancellationToken);

    /// <summary>Leases runs that are due, for one engine instance to execute.</summary>
    /// <param name="owner">The engine instance that takes the leases.</param>
    /// <param name="now">The current time, which decides which runs are due.</param>
    /// <param name="leaseDuration">How long each lease lasts unless it is renewed.</param>
    /// <param name="maxCount">The most runs to lease.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    /// The leased runs, each with a new <see cref="WorkflowRun.Lease"/> that expires at
    /// <paramref name="now"/> + <paramref name="leaseDuration"/>. A run is leased to one instance at a time.
    /// </returns>
    Task<IReadOnlyList<WorkflowRun>> AcquireDueRunsAsync(
        string owner,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        int maxCount,
        CancellationToken cancellationToken);

    /// <summary>Extends a lease, so a long execution keeps its run.</summary>
    /// <param name="lease">The lease to extend.</param>
    /// <param name="expiresAt">The lease's new expiry.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    /// The extended lease, or <see langword="null"/> when <paramref name="lease"/> is no longer the run's current lease.
    /// </returns>
    Task<WorkflowLease?> RenewLeaseAsync(WorkflowLease lease, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>Gives up a lease without changing the run, so another instance can execute it at once.</summary>
    /// <param name="lease">The lease to give up. A lease that is no longer current is ignored.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the lease is released.</returns>
    Task ReleaseLeaseAsync(WorkflowLease lease, CancellationToken cancellationToken);

    /// <summary>Gets a run's journal, which a replay reads instead of repeating completed operations.</summary>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The run's journal entries, one per operation name.</returns>
    Task<IReadOnlyList<JournalEntry>> GetJournalAsync(string workflowId, CancellationToken cancellationToken);

    /// <summary>Adds an entry to a run's journal, or replaces the entry with the same name.</summary>
    /// <param name="lease">The run's current lease.</param>
    /// <param name="entry">The entry to save.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the entry is durable.</returns>
    /// <exception cref="LeaseLostException"><paramref name="lease"/> is no longer the run's current lease.</exception>
    Task SaveJournalEntryAsync(WorkflowLease lease, JournalEntry entry, CancellationToken cancellationToken);

    /// <summary>Parks a run until a timer is due or a matching event arrives, and releases its lease.</summary>
    /// <param name="lease">The run's current lease.</param>
    /// <param name="wakeAt">When the run is due without an event; <see langword="null"/> when only an event can wake it.</param>
    /// <param name="waits">The events the run waits for. They replace the waits of an earlier park.</param>
    /// <param name="wakeOnCancel">
    /// Whether a cancel request makes the run due at once. The engine passes <see langword="true"/> when the execution
    /// that parks has not thrown the run's <see cref="WorkflowCanceledException"/>, and <see langword="false"/> when it
    /// has, or when it parks a run that it cannot execute.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the run is parked.</returns>
    /// <exception cref="LeaseLostException"><paramref name="lease"/> is no longer the run's current lease.</exception>
    /// <remarks>
    /// When an event that matches one of the waits is already stored, or <paramref name="wakeOnCancel"/> is
    /// <see langword="true"/> and the run has a cancel request, the run is due at once.
    /// </remarks>
    Task ParkRunAsync(
        WorkflowLease lease,
        DateTimeOffset? wakeAt,
        IReadOnlyList<EventWait> waits,
        bool wakeOnCancel,
        CancellationToken cancellationToken);

    /// <summary>Completes a run with its result, and releases its lease.</summary>
    /// <param name="lease">The run's current lease.</param>
    /// <param name="result">The serialized result, as JSON.</param>
    /// <param name="finishedAt">When the run completed.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the result is durable.</returns>
    /// <remarks>
    /// For a child run, the same transaction publishes <see cref="WorkflowEvent.ForFinishedChild"/> as
    /// <see cref="PublishEventAsync"/> does, so the parent never misses its child's result.
    /// </remarks>
    /// <exception cref="LeaseLostException"><paramref name="lease"/> is no longer the run's current lease.</exception>
    Task CompleteRunAsync(WorkflowLease lease, string result, DateTimeOffset finishedAt, CancellationToken cancellationToken);

    /// <summary>Fails a run with the error the workflow threw, and releases its lease.</summary>
    /// <param name="lease">The run's current lease.</param>
    /// <param name="error">The error that failed the run.</param>
    /// <param name="finishedAt">When the run failed.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the failure is durable.</returns>
    /// <remarks>
    /// For a child run, the same transaction publishes <see cref="WorkflowEvent.ForFinishedChild"/> as
    /// <see cref="PublishEventAsync"/> does, so the parent never misses its child's failure.
    /// </remarks>
    /// <exception cref="LeaseLostException"><paramref name="lease"/> is no longer the run's current lease.</exception>
    Task FailRunAsync(WorkflowLease lease, WorkflowError error, DateTimeOffset finishedAt, CancellationToken cancellationToken);

    /// <summary>
    /// Ends a run as <see cref="WorkflowStatus.Canceled"/> with the <see cref="WorkflowCanceledException"/> that left
    /// the workflow, and releases its lease.
    /// </summary>
    /// <param name="lease">The run's current lease.</param>
    /// <param name="error">The error made from the exception.</param>
    /// <param name="finishedAt">When the run was canceled.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the cancel is durable.</returns>
    /// <remarks>
    /// <para>
    /// For a child run, the same transaction publishes <see cref="WorkflowEvent.ForFinishedChild"/> as
    /// <see cref="PublishEventAsync"/> does, so the parent never misses its child's end.
    /// </para>
    /// <para>
    /// The same transaction also requests the cancel of the run's unfinished children, as
    /// <see cref="RequestCancelAsync"/> does, so a child that the run started after its cancel request does not run on
    /// alone.
    /// </para>
    /// </remarks>
    /// <exception cref="LeaseLostException"><paramref name="lease"/> is no longer the run's current lease.</exception>
    Task CancelRunAsync(WorkflowLease lease, WorkflowError error, DateTimeOffset finishedAt, CancellationToken cancellationToken);

    /// <summary>Requests the cancel of an unfinished run and of its unfinished children, and makes them due at once.</summary>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="reason">The reason to store with the request, or <see langword="null"/>.</param>
    /// <param name="requestedAt">When the cancel was requested. It is the time that the runs are due.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    /// <see langword="true"/> when the run is unfinished and now has a cancel request, also one from an earlier call;
    /// <see langword="false"/> when no run has the id or the run has finished.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The store sets <see cref="WorkflowRun.CancelRequestedAt"/> and <see cref="WorkflowRun.CancelReason"/> on the run
    /// and on every unfinished run below it (<see cref="WorkflowRun.ParentWorkflowId"/>), in one transaction. A run
    /// that already has a cancel request keeps it unchanged and is not woken again, so the reason that a replay
    /// delivers never changes.
    /// </para>
    /// <para>
    /// A run that an engine executes is not woken: the engine reads the request when it renews the lease, and a park
    /// of the run finds it.
    /// </para>
    /// </remarks>
    Task<bool> RequestCancelAsync(string workflowId, string? reason, DateTimeOffset requestedAt, CancellationToken cancellationToken);

    /// <summary>Stores an event and makes every parked run with a matching wait due at once.</summary>
    /// <param name="workflowEvent">The event. An event whose id is already stored is ignored.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The number of runs the event woke.</returns>
    /// <remarks>
    /// A parked run that waits for the event wakes also when the event's <see cref="WorkflowEvent.PublishedAt"/> is
    /// before the run's <see cref="WorkflowRun.CreatedAt"/>. The store may keep such an event with the creation time of
    /// the newest run that it woke.
    /// </remarks>
    Task<int> PublishEventAsync(WorkflowEvent workflowEvent, CancellationToken cancellationToken);

    /// <summary>Finds the oldest stored event that matches a wait of a run.</summary>
    /// <param name="workflowId">The id of the waiting run.</param>
    /// <param name="eventName">The name the event type is registered under.</param>
    /// <param name="correlationKey">The wait's correlation key.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The event, or <see langword="null"/> when no stored event matches.</returns>
    Task<WorkflowEvent?> FindEventAsync(
        string workflowId,
        string eventName,
        string correlationKey,
        CancellationToken cancellationToken);

    /// <summary>Saves the journal entry of a send and its message in the outbox, in one transaction.</summary>
    /// <param name="lease">The run's current lease.</param>
    /// <param name="entry">The send's journal entry. It replaces any entry with the same name, as in <see cref="SaveJournalEntryAsync"/>.</param>
    /// <param name="message">The message, due at once and without a lease. A message whose id is already stored is kept as it is.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the entry and the message are durable.</returns>
    /// <exception cref="LeaseLostException"><paramref name="lease"/> is no longer the run's current lease. Nothing is saved.</exception>
    Task SaveMessageAsync(WorkflowLease lease, JournalEntry entry, OutboxMessage message, CancellationToken cancellationToken);

    /// <summary>Leases outbox messages that are due, for one relay to hand to the transport.</summary>
    /// <param name="owner">The engine instance that takes the leases.</param>
    /// <param name="now">The current time, which decides which messages are due.</param>
    /// <param name="leaseDuration">How long each lease lasts.</param>
    /// <param name="maxCount">The most messages to lease.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    /// The leased messages, earliest due first, each with a new <see cref="OutboxMessage.Lease"/>. A message is due when
    /// its <see cref="OutboxMessage.DueAt"/> has passed and it has no lease or its lease has expired. A message is
    /// leased to one relay at a time.
    /// </returns>
    Task<IReadOnlyList<OutboxMessage>> AcquireDueMessagesAsync(
        string owner,
        DateTimeOffset now,
        TimeSpan leaseDuration,
        int maxCount,
        CancellationToken cancellationToken);

    /// <summary>Removes a message that the transport has, so no relay sends it again.</summary>
    /// <param name="lease">The lease the relay sent the message under.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the message is removed.</returns>
    /// <remarks>The message is removed even when the lease is no longer current, because the transport has it.</remarks>
    Task CompleteMessageAsync(MessageLease lease, CancellationToken cancellationToken);

    /// <summary>Records a failed send, releases the lease, and makes the message due again later.</summary>
    /// <param name="lease">The lease the relay tried to send the message under.</param>
    /// <param name="dueAt">When the relay may try again.</param>
    /// <param name="error">Why the send failed.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the failure is durable.</returns>
    /// <remarks>
    /// The store adds one to <see cref="OutboxMessage.Attempts"/>. When <paramref name="lease"/> is no longer the
    /// message's current lease, another relay holds the message, and nothing changes.
    /// </remarks>
    Task RetryMessageAsync(MessageLease lease, DateTimeOffset dueAt, string error, CancellationToken cancellationToken);

    /// <summary>Deletes runs that finished before a time, with their journals.</summary>
    /// <param name="finishedBefore">The time that a run must have finished before.</param>
    /// <param name="maxCount">The most runs to delete.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The number of runs deleted; less than <paramref name="maxCount"/> when no more runs can be deleted.</returns>
    /// <remarks>
    /// The store deletes the runs that finished first. It keeps a run whose parent is unfinished, because the parent
    /// reads the result of its child. A run whose parent is finished or deleted can be deleted. Outbox messages stay,
    /// so the relay still sends a message of a deleted run.
    /// </remarks>
    Task<int> DeleteFinishedRunsAsync(DateTimeOffset finishedBefore, int maxCount, CancellationToken cancellationToken);

    /// <summary>Deletes events, published before a time, that no unfinished run can match.</summary>
    /// <param name="publishedBefore">The time that an event must have been published before.</param>
    /// <param name="maxCount">The most events to delete.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The number of events deleted; less than <paramref name="maxCount"/> when no more events can be deleted.</returns>
    /// <remarks>
    /// An event matches only runs that it is not older than, so the store deletes only events that are older than every
    /// unfinished run. A run that took an event keeps a copy in its journal, so its replay
    /// never needs the deleted event.
    /// </remarks>
    Task<int> DeleteEventsAsync(DateTimeOffset publishedBefore, int maxCount, CancellationToken cancellationToken);

    /// <summary>Deletes a finished run, its child runs and their journals.</summary>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns><see langword="true"/> when the store deleted the run; <see langword="false"/> when no run has the id.</returns>
    /// <remarks>
    /// The store deletes the run and its child runs, with their children, in one transaction. Outbox messages stay, so
    /// the relay still sends a message of a deleted run.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The run or one of its child runs is unfinished, or the run's parent is unfinished and may still read its result.
    /// Nothing is deleted.
    /// </exception>
    Task<bool> DeleteRunAsync(string workflowId, CancellationToken cancellationToken);
}
