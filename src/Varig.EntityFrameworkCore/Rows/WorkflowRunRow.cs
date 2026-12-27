using Varig.Storage;

namespace Varig.EntityFrameworkCore.Rows;

internal sealed class WorkflowRunRow
{
    public required string Id { get; set; }

    public long Number { get; set; }

    public required string WorkflowName { get; set; }

    public int WorkflowVersion { get; set; }

    public string? ParentWorkflowId { get; set; }

    public string? TraceParent { get; set; }

    public string? TraceState { get; set; }

    public required string Input { get; set; }

    public WorkflowStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? WakeAt { get; set; }

    public Guid? LeaseId { get; set; }

    public string? LeaseOwner { get; set; }

    public DateTimeOffset? LeaseExpiresAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public DateTimeOffset? CancelRequestedAt { get; set; }

    public string? CancelReason { get; set; }

    public string? Result { get; set; }

    public string? ErrorType { get; set; }

    public string? ErrorMessage { get; set; }

    public string? ErrorStackTrace { get; set; }

    public static WorkflowRunRow From(WorkflowRun run) => new()
    {
        Id = run.Id,
        WorkflowName = run.WorkflowName,
        WorkflowVersion = run.WorkflowVersion,
        ParentWorkflowId = run.ParentWorkflowId,
        TraceParent = run.TraceParent,
        TraceState = run.TraceState,
        Input = run.Input,
        Status = run.Status,
        CreatedAt = run.CreatedAt.ToUniversalTime(),
        WakeAt = run.WakeAt?.ToUniversalTime(),
        LeaseId = run.Lease?.Id,
        LeaseOwner = run.Lease?.Owner,
        LeaseExpiresAt = run.Lease?.ExpiresAt.ToUniversalTime(),
        FinishedAt = run.FinishedAt?.ToUniversalTime(),
        CancelRequestedAt = run.CancelRequestedAt?.ToUniversalTime(),
        CancelReason = run.CancelReason,
        Result = run.Result,
        ErrorType = run.Error?.Type,
        ErrorMessage = run.Error?.Message,
        ErrorStackTrace = run.Error?.StackTrace,
    };

    public WorkflowRun ToRun() => new()
    {
        Id = Id,
        WorkflowName = WorkflowName,
        WorkflowVersion = WorkflowVersion,
        ParentWorkflowId = ParentWorkflowId,
        TraceParent = TraceParent,
        TraceState = TraceState,
        Input = Input,
        Status = Status,
        CreatedAt = CreatedAt,
        WakeAt = WakeAt,
        Lease = LeaseId is { } leaseId
            ? new WorkflowLease
            {
                WorkflowId = Id,
                Id = leaseId,
                Owner = LeaseOwner ?? string.Empty,
                ExpiresAt = LeaseExpiresAt ?? CreatedAt,
            }
            : null,
        FinishedAt = FinishedAt,
        CancelRequestedAt = CancelRequestedAt,
        CancelReason = CancelReason,
        Result = Result,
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
