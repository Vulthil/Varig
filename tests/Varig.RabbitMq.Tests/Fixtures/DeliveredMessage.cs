namespace Varig.RabbitMq.Tests.Fixtures;

internal sealed record DeliveredMessage(
    string Exchange,
    string Body,
    string? MessageId,
    string? Type,
    string? ContentType,
    bool Persistent,
    string? WorkflowId,
    string? TraceParent = null);
