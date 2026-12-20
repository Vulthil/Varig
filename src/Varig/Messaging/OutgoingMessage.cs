namespace Varig.Messaging;

/// <summary>A message from the outbox, ready for a transport to send.</summary>
public sealed record OutgoingMessage
{
    /// <summary>Gets the message's stable id.</summary>
    /// <value>
    /// <c>{WorkflowId}:{Name}</c>. It is the same on every attempt, so a consumer can drop a second delivery.
    /// </value>
    public required string MessageId { get; init; }

    /// <summary>Gets the id of the run that sent the message.</summary>
    /// <value>The workflow id.</value>
    public required string WorkflowId { get; init; }

    /// <summary>Gets the name the message type is registered under.</summary>
    /// <value>The registered name.</value>
    public required string MessageName { get; init; }

    /// <summary>Gets the registered message type.</summary>
    /// <value>The type the message was read back as.</value>
    public required Type MessageType { get; init; }

    /// <summary>Gets the message.</summary>
    /// <value>The message, read back from <see cref="Payload"/> as <see cref="MessageType"/>.</value>
    public required object Message { get; init; }

    /// <summary>Gets the message as JSON, as the outbox stores it.</summary>
    /// <value>The serialized message.</value>
    public required string Payload { get; init; }

    /// <summary>Gets when the run sent the message.</summary>
    /// <value>The time of the send, to the microsecond.</value>
    public required DateTimeOffset CreatedAt { get; init; }
}
