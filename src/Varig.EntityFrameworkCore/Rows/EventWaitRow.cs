using Varig.Storage;

namespace Varig.EntityFrameworkCore.Rows;

internal sealed class EventWaitRow
{
    public required string WorkflowId { get; set; }

    public required string Name { get; set; }

    public required string EventType { get; set; }

    public required string CorrelationKey { get; set; }

    public static EventWaitRow From(string workflowId, EventWait wait) => new()
    {
        WorkflowId = workflowId,
        Name = wait.Name,
        EventType = wait.EventType,
        CorrelationKey = wait.CorrelationKey,
    };
}
