using Varig.Storage;

namespace Varig.EntityFrameworkCore.Rows;

internal sealed class WorkflowEventRow
{
    public Guid Id { get; set; }

    public required string EventType { get; set; }

    public required string CorrelationKey { get; set; }

    public required string Payload { get; set; }

    public DateTimeOffset PublishedAt { get; set; }

    public string? TraceParent { get; set; }

    public string? TraceState { get; set; }

    public static WorkflowEventRow From(WorkflowEvent workflowEvent) => new()
    {
        Id = workflowEvent.Id,
        EventType = workflowEvent.EventType,
        CorrelationKey = workflowEvent.CorrelationKey,
        Payload = workflowEvent.Payload,
        PublishedAt = workflowEvent.PublishedAt.ToUniversalTime(),
        TraceParent = workflowEvent.TraceParent,
        TraceState = workflowEvent.TraceState,
    };

    public WorkflowEvent ToEvent() => new(Id, EventType, CorrelationKey, Payload, PublishedAt)
    {
        TraceParent = TraceParent,
        TraceState = TraceState,
    };
}
