
namespace Varig.EntityFrameworkCore.Rows;

internal sealed class JournalEntryRow
{
    public required string WorkflowId { get; set; }

    public required string Name { get; set; }

    public JournalEntryKind Kind { get; set; }

    public JournalEntryStatus Status { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public int Attempt { get; set; }

    public DateTimeOffset? DueAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public string? Result { get; set; }

    public Guid? EventId { get; set; }

    public string? ErrorType { get; set; }

    public string? ErrorMessage { get; set; }

    public string? ErrorStackTrace { get; set; }

    public static JournalEntryRow From(string workflowId, JournalEntry entry)
    {
        var row = new JournalEntryRow { WorkflowId = workflowId, Name = entry.Name };
        row.CopyFrom(entry);
        return row;
    }

    public void CopyFrom(JournalEntry entry)
    {
        Kind = entry.Kind;
        Status = entry.Status;
        StartedAt = entry.StartedAt.ToUniversalTime();
        Attempt = entry.Attempt;
        DueAt = entry.DueAt?.ToUniversalTime();
        FinishedAt = entry.FinishedAt?.ToUniversalTime();
        Result = entry.Result;
        EventId = entry.EventId;
        ErrorType = entry.Error?.Type;
        ErrorMessage = entry.Error?.Message;
        ErrorStackTrace = entry.Error?.StackTrace;
    }

    public JournalEntry ToEntry() => new()
    {
        Name = Name,
        Kind = Kind,
        Status = Status,
        StartedAt = StartedAt,
        Attempt = Attempt,
        DueAt = DueAt,
        FinishedAt = FinishedAt,
        Result = Result,
        EventId = EventId,
        Error = ErrorType is { } errorType
            ? new WorkflowError
            {
                Type = errorType,
                Message = ErrorMessage ?? string.Empty,
                StackTrace = ErrorStackTrace,
            }
            : null,
    };
}
