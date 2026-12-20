using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>A published event as the store keeps it until the runs that wait for it have taken it.</summary>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record WorkflowEvent
{
    /// <summary>The name of the event that a finished child run publishes for its parent.</summary>
    /// <remarks>
    /// Varig reserves event names that start with <c>Varig.</c>, so no application event can have this name.
    /// </remarks>
    public const string ChildFinishedEventName = "Varig.ChildFinished";

    /// <summary>Gets the event's id.</summary>
    /// <value>A unique id. Publishing the same id again has no effect.</value>
    public required Guid Id { get; init; }

    /// <summary>Gets the name of the event.</summary>
    /// <value>The name the event type is registered under.</value>
    public required string EventName { get; init; }

    /// <summary>Gets the key that matches the event to waits.</summary>
    /// <value>The correlation key.</value>
    public required string CorrelationKey { get; init; }

    /// <summary>Gets the serialized event.</summary>
    /// <value>The event as JSON.</value>
    public required string Payload { get; init; }

    /// <summary>Gets when the event was published.</summary>
    /// <value>The publish time, to the microsecond.</value>
    public required DateTimeOffset PublishedAt { get; init; }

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
    /// <returns>An event named <see cref="ChildFinishedEventName"/>.</returns>
    /// <remarks>
    /// A store publishes it in the transaction that completes or fails a run with a
    /// <see cref="WorkflowRun.ParentWorkflowId"/>. The parent waits for it, then reads the child run's result or error,
    /// so the event carries no payload.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="childWorkflowId"/> is <see langword="null"/>.</exception>
    public static WorkflowEvent ForFinishedChild(string childWorkflowId, DateTimeOffset finishedAt)
    {
        ArgumentNullException.ThrowIfNull(childWorkflowId);
        return new WorkflowEvent
        {
            Id = Guid.CreateVersion7(finishedAt),
            EventName = ChildFinishedEventName,
            CorrelationKey = childWorkflowId,
            Payload = "{}",
            PublishedAt = finishedAt,
        };
    }
}
