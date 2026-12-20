using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>
/// A message that a run sent with <see cref="IWorkflowContext.SendAsync{TMessage}"/>, kept in the outbox until a relay
/// has handed it to the message transport.
/// </summary>
/// <remarks>
/// The store saves the message in the same transaction as the journal entry of the send, so a run that a replay
/// finds past the send has always stored its message, and a replay never stores it twice.
/// </remarks>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record OutboxMessage
{
    /// <summary>Gets the message's id, which the transport passes on so a consumer can drop a second delivery.</summary>
    /// <value><c>{WorkflowId}:{Name}</c>, where the name is the send's durable operation name.</value>
    public required string Id { get; init; }

    /// <summary>Gets the id of the run that sent the message.</summary>
    /// <value>The workflow id.</value>
    public required string WorkflowId { get; init; }

    /// <summary>Gets the stable name of the message type.</summary>
    /// <value>The name the message type was registered under with <see cref="VarigBuilder.AddMessage{TMessage}(string)"/>.</value>
    public required string MessageName { get; init; }

    /// <summary>Gets the W3C <c>traceparent</c> of the execution that sent the message.</summary>
    /// <value>
    /// The id of the <see cref="System.Diagnostics.Activity"/> that was current when the run sent the message;
    /// <see langword="null"/> when none was. The relay's send span is a child of it, and a transport passes the send span
    /// on in the message's headers, so the service that receives the message continues the run's trace.
    /// </value>
    public string? TraceParent { get; init; }

    /// <summary>Gets the W3C <c>tracestate</c> of the execution that sent the message.</summary>
    /// <value>
    /// The vendor data of the trace in <see cref="TraceParent"/>; <see langword="null"/> when it had none, or more than
    /// the 512 characters that W3C asks every system to keep.
    /// </value>
    public string? TraceState { get; init; }

    /// <summary>Gets the serialized message.</summary>
    /// <value>JSON.</value>
    public required string Payload { get; init; }

    /// <summary>Gets when the run sent the message.</summary>
    /// <value>The send time.</value>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Gets when the relay may hand the message to the transport: at once, or after a failed attempt's delay.</summary>
    /// <value>The due time.</value>
    public required DateTimeOffset DueAt { get; init; }

    /// <summary>Gets how many times the relay failed to hand the message to the transport.</summary>
    /// <value>0 until a send fails.</value>
    public int Attempts { get; init; }

    /// <summary>Gets why the last attempt failed.</summary>
    /// <value>The exception's type and message; <see langword="null"/> until a send fails.</value>
    public string? LastError { get; init; }

    /// <summary>Gets the lease of the relay that hands the message to the transport.</summary>
    /// <value>The current lease, or <see langword="null"/> when no relay holds the message.</value>
    public MessageLease? Lease { get; init; }
}
