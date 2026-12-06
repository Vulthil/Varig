namespace Varig.Storage;

/// <summary>A published event as the store keeps it until the runs that wait for it have taken it.</summary>
/// <param name="Id">The event's id. Publishing the same id again has no effect.</param>
/// <param name="EventType">The stable name of the event type.</param>
/// <param name="CorrelationKey">The key that matches the event to waits.</param>
/// <param name="Payload">The serialized event, as JSON.</param>
/// <param name="PublishedAt">When the event was published.</param>
public sealed record WorkflowEvent(Guid Id, string EventType, string CorrelationKey, string Payload, DateTimeOffset PublishedAt);
