namespace Varig.Messaging;

/// <summary>
/// Hands the messages that runs send to a message broker or another system. A transport package, such as
/// Varig.RabbitMq, implements it; workflow code never uses it.
/// </summary>
/// <remarks>
/// <para>
/// The relay calls <see cref="SendAsync"/> for each message in the outbox, and removes the message when the call
/// completes. A send can repeat: after a crash between the send and the removal, or when the relay's lease on the
/// message ran out. Pass <see cref="OutgoingMessage.MessageId"/> on, so the consumer can drop a second delivery.
/// </para>
/// <para>
/// Varig adds a member to this interface only with a default implementation, so a class of your own that implements it,
/// such as a transport for another broker, still compiles after an update.
/// </para>
/// </remarks>
public interface IMessageTransport
{
    /// <summary>Hands one message to the broker.</summary>
    /// <param name="message">The message and its stable id.</param>
    /// <param name="cancellationToken">A token that cancels the send. The relay sends the message again later.</param>
    /// <returns>A task that completes when the broker has the message. A failed task makes the relay try again later.</returns>
    Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken);
}
