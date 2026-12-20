using Varig.Storage;

namespace Varig;

/// <summary>One run of a workflow as the store keeps it.</summary>
/// <remarks>
/// An application can serialize a new run with System.Text.Json and start it later with
/// <see cref="IWorkflowClient.StartRunAsync"/>, so its JSON is stored data: a later version of Varig keeps the property
/// names and adds no required property.
/// </remarks>
public sealed record WorkflowRun
{
    /// <summary>Gets the id the caller chose when it started the run. It is unique in the store.</summary>
    /// <value>The workflow id.</value>
    public required string Id { get; init; }

    /// <summary>Gets the stable name of the workflow the run executes.</summary>
    /// <value>The name the workflow was registered under.</value>
    public required string WorkflowName { get; init; }

    /// <summary>Gets the version of the workflow that the run started on. It never changes.</summary>
    /// <value>
    /// The workflow's <see cref="WorkflowVersionAttribute.Version"/> when the run was created; 1 by default.
    /// </value>
    public int WorkflowVersion { get; init; } = 1;

    /// <summary>Gets the id of the run that started this run as a child workflow.</summary>
    /// <value>
    /// The parent's workflow id; <see langword="null"/> for a run that a caller started. When a child run finishes, the
    /// store publishes <see cref="WorkflowEvent.ForFinishedChild"/> for it, which wakes the parent.
    /// </value>
    public string? ParentWorkflowId { get; init; }

    /// <summary>Gets the W3C <c>traceparent</c> of the trace that started the run.</summary>
    /// <value>
    /// The id of the <see cref="System.Diagnostics.Activity"/> that was current when the run was created;
    /// <see langword="null"/> when none was. Every execution of the run is a span in this trace, so a run that executes
    /// days later still shows in the trace of the request that started it. See <see cref="VarigTelemetry"/>.
    /// </value>
    public string? TraceParent { get; init; }

    /// <summary>Gets the W3C <c>tracestate</c> of the trace that started the run.</summary>
    /// <value>
    /// The vendor data of the trace in <see cref="TraceParent"/>; <see langword="null"/> when it had none, or more than
    /// the 512 characters that W3C asks every system to keep.
    /// </value>
    public string? TraceState { get; init; }

    /// <summary>Gets the run's serialized input.</summary>
    /// <value>JSON.</value>
    public required string Input { get; init; }

    /// <summary>Gets where the run is in its life.</summary>
    /// <value>The run's status.</value>
    public WorkflowStatus Status { get; init; }

    /// <summary>Gets when the run was created.</summary>
    /// <value>The creation time.</value>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Gets when a pending or parked run is due to execute.</summary>
    /// <value>The due time; <see langword="null"/> for a parked run that only an event can wake, or a finished run.</value>
    public DateTimeOffset? WakeAt { get; init; }

    /// <summary>Gets the lease of the engine instance that executes the run.</summary>
    /// <value>The lease; <see langword="null"/> when no instance executes the run.</value>
    public WorkflowLease? Lease { get; init; }

    /// <summary>Gets when the run completed, failed or was canceled.</summary>
    /// <value>The finish time; <see langword="null"/> while the run is pending or parked.</value>
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>Gets when the store took the first cancel request for the run.</summary>
    /// <value>
    /// The time of the first <see cref="IWorkflowClient.CancelAsync"/> for the run or for one of its ancestors;
    /// <see langword="null"/> when no cancel was requested. A later request never changes it.
    /// </value>
    public DateTimeOffset? CancelRequestedAt { get; init; }

    /// <summary>Gets the reason that the first cancel request for the run gave.</summary>
    /// <value>
    /// The reason; <see langword="null"/> when no cancel was requested or the request gave none. A later request never
    /// changes it, so every replay delivers the same <see cref="WorkflowCanceledException.Reason"/>.
    /// </value>
    public string? CancelReason { get; init; }

    /// <summary>Gets the serialized result of a completed run.</summary>
    /// <value>JSON; <see langword="null"/> unless the run completed.</value>
    public string? Result { get; init; }

    /// <summary>Gets the error of a failed or canceled run.</summary>
    /// <value>The error; <see langword="null"/> unless the run failed or was canceled.</value>
    public WorkflowError? Error { get; init; }
}
