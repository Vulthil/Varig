using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>A published event as the store keeps it until the runs that wait for it have taken it.</summary>
/// <param name="Id">The event's id. Publishing the same id again has no effect.</param>
/// <param name="EventType">The stable name of the event type.</param>
/// <param name="CorrelationKey">The key that matches the event to waits.</param>
/// <param name="Payload">The serialized event, as JSON.</param>
/// <param name="PublishedAt">When the event was published.</param>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record WorkflowEvent(Guid Id, string EventType, string CorrelationKey, string Payload, DateTimeOffset PublishedAt)
{
    /// <summary>The event type of the event that a finished child run publishes for its parent.</summary>
    /// <remarks>
    /// Varig reserves event types that start with <c>Varig.</c>, so no application event can have this type.
    /// </remarks>
    public const string ChildFinishedEventType = "Varig.ChildFinished";

    /// <summary>Gets the W3C <c>traceparent</c> of the code that published the event.</summary>
    /// <value>
    /// The id of the <see cref="System.Diagnostics.Activity"/> that was current when the event was published or received;
    /// <see langword="null"/> when none was, and for <see cref="ForFinishedChild"/>. The execution that takes the event
    /// links to this trace, so a tracing tool leads from the code that published the event to the run that it woke.
    /// </value>
    public string? TraceParent { get; init; }

    /// <summary>Gets the W3C <c>tracestate</c> of the code that published the event.</summary>
    /// <value>
    /// The vendor data of the trace in <see cref="TraceParent"/>; <see langword="null"/> when it had none, or more than
    /// the 512 characters that W3C asks every system to keep.
    /// </value>
    public string? TraceState { get; init; }

    /// <summary>Creates the event that a child run publishes when it completes or fails.</summary>
    /// <param name="childWorkflowId">The child run's id, which is the event's correlation key.</param>
    /// <param name="finishedAt">When the child run finished, which is when the event is published.</param>
    /// <returns>An event of type <see cref="ChildFinishedEventType"/>.</returns>
    /// <remarks>
    /// A store publishes it in the transaction that completes or fails a run with a
    /// <see cref="WorkflowRun.ParentWorkflowId"/>. The parent waits for it, then reads the child run's result or error,
    /// so the event carries no payload.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="childWorkflowId"/> is <see langword="null"/>.</exception>
    public static WorkflowEvent ForFinishedChild(string childWorkflowId, DateTimeOffset finishedAt)
    {
        ArgumentNullException.ThrowIfNull(childWorkflowId);
        return new WorkflowEvent(Guid.CreateVersion7(finishedAt), ChildFinishedEventType, childWorkflowId, "{}", finishedAt);
    }
}
