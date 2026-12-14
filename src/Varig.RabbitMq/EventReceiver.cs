using System.Text.Json;

namespace Varig.RabbitMq;

internal sealed class EventReceiver<TEvent> : IEventReceiver
    where TEvent : class
{
    public Type EventType => typeof(TEvent);

    public object Deserialize(ReadOnlyMemory<byte> body, JsonSerializerOptions serializerOptions) =>
        JsonSerializer.Deserialize<TEvent>(body.Span, serializerOptions)
        ?? throw new JsonException($"The message body is the JSON null, not a '{typeof(TEvent)}' event.");

    public Task ReceiveAsync(IWorkflowClient client, object workflowEvent, string? messageId, CancellationToken cancellationToken) =>
        client.ReceiveEventAsync((TEvent)workflowEvent, messageId, cancellationToken);
}
