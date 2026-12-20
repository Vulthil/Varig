namespace Varig.Messaging;

/// <summary>
/// Reads how Varig names event types and finds their correlation keys, for a transport that receives events from a
/// message broker and gives them to <see cref="IWorkflowClient.ReceiveEventAsync"/>.
/// </summary>
/// <remarks>
/// <para><see cref="VarigServiceCollectionExtensions.AddVarig"/> registers it as a singleton.</para>
/// <para>
/// Varig adds a member to this interface only with a default implementation, so a class of your own that implements it,
/// such as a test double, still compiles after an update.
/// </para>
/// </remarks>
public interface IEventRegistry
{
    /// <summary>Gets the name of an event type, which the store saves with its events and waits.</summary>
    /// <param name="eventType">The event type.</param>
    /// <returns>The name that <see cref="VarigBuilder.AddEvent{TEvent}(string)"/> registered, or the class name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="eventType"/> is <see langword="null"/>.</exception>
    string GetEventName(Type eventType);

    /// <summary>
    /// Gets whether an event type has a correlation key, so <see cref="IWorkflowClient.ReceiveEventAsync"/> can receive it.
    /// </summary>
    /// <param name="eventType">The event type.</param>
    /// <returns>
    /// <see langword="true"/> when <see cref="VarigBuilder.AddEvent{TEvent}(Func{TEvent, string})"/> registered how to read the
    /// key.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="eventType"/> is <see langword="null"/>.</exception>
    bool HasCorrelationKey(Type eventType);
}
