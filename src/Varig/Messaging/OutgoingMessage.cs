namespace Varig.Messaging;

/// <summary>A message from the outbox, ready for a transport to send.</summary>
/// <param name="MessageId">
/// The message's stable id, <c>{WorkflowId}:{Name}</c>. It is the same on every attempt, so a consumer can drop a
/// second delivery.
/// </param>
/// <param name="WorkflowId">The id of the run that sent the message.</param>
/// <param name="MessageName">The name the message type is registered under.</param>
/// <param name="MessageType">The registered message type.</param>
/// <param name="Message">The message, read back from <paramref name="Payload"/> as <paramref name="MessageType"/>.</param>
/// <param name="Payload">The message as JSON, as the outbox stores it.</param>
/// <param name="CreatedAt">When the run sent the message.</param>
public sealed record OutgoingMessage(
    string MessageId,
    string WorkflowId,
    string MessageName,
    Type MessageType,
    object Message,
    string Payload,
    DateTimeOffset CreatedAt);
