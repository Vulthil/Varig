using System.Text.Json;

namespace Varig.RabbitMq;

internal interface IEventReceiver
{
    Type EventType { get; }

    object Deserialize(ReadOnlyMemory<byte> body, JsonSerializerOptions serializerOptions);

    Task ReceiveAsync(IWorkflowClient client, object workflowEvent, string? messageId, CancellationToken cancellationToken);
}
