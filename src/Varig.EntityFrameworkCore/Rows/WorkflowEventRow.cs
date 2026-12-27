using Varig.Storage;

namespace Varig.EntityFrameworkCore.Rows;

internal sealed class WorkflowEventRow
{
    public Guid Id { get; set; }

    public required string EventName { get; set; }

    public required string CorrelationKey { get; set; }

    public required string Payload { get; set; }

    public DateTimeOffset PublishedAt { get; set; }

    public long? NewestRunNumber { get; set; }

    public string? TraceParent { get; set; }

    public string? TraceState { get; set; }

    public static WorkflowEventRow From(WorkflowEvent workflowEvent, long? newestRunNumber) => new()
    {
        Id = workflowEvent.Id,
        EventName = workflowEvent.EventName,
        CorrelationKey = workflowEvent.CorrelationKey,
        Payload = workflowEvent.Payload,
        PublishedAt = workflowEvent.PublishedAt.ToUniversalTime(),
        NewestRunNumber = newestRunNumber,
        TraceParent = workflowEvent.TraceParent,
        TraceState = workflowEvent.TraceState,
    };

    public WorkflowEvent ToEvent() => new()
    {
        Id = Id,
        EventName = EventName,
        CorrelationKey = CorrelationKey,
        Payload = Payload,
        PublishedAt = PublishedAt,
        TraceParent = TraceParent,
        TraceState = TraceState,
    };
}
