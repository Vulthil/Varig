namespace Varig;

/// <summary>
/// One of the events that <see cref="IWorkflowContext.WaitForAnyEventAsync(string, IReadOnlyList{ExpectedEvent}, TimeSpan)"/>
/// waits for: an event type and the correlation key that matches the event to the wait.
/// </summary>
public sealed record ExpectedEvent
{
    private ExpectedEvent(Type eventType, string correlationKey)
    {
        EventType = eventType;
        CorrelationKey = correlationKey;
    }

    /// <summary>Gets the event's type.</summary>
    /// <value>
    /// The type that <see cref="Of{TEvent}(string)"/> got. The wait matches events by the type's stable name: the class
    /// name, unless <see cref="VarigBuilder.AddEvent{TEvent}(string)"/> registered another.
    /// </value>
    public Type EventType { get; }

    /// <summary>Gets the key that matches the event to the wait.</summary>
    /// <value>The correlation key, such as the id of the order the event is about.</value>
    public string CorrelationKey { get; }

    /// <summary>Expects an event of type <typeparamref name="TEvent"/> with the correlation key.</summary>
    /// <typeparam name="TEvent">The event's type.</typeparam>
    /// <param name="correlationKey">The key that matches the event to the wait, such as the id of the order the event is about.</param>
    /// <returns>The expected event.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="correlationKey"/> is <see langword="null"/>.</exception>
    public static ExpectedEvent Of<TEvent>(string correlationKey)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(correlationKey);
        return new ExpectedEvent(typeof(TEvent), correlationKey);
    }
}
