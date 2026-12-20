using Varig.Storage;

namespace Varig.EntityFrameworkCore.Rows;

internal sealed class OutboxMessageRow
{
    public required string Id { get; set; }

    public required string WorkflowId { get; set; }

    public required string MessageName { get; set; }

    public string? TraceParent { get; set; }

    public string? TraceState { get; set; }

    public required string Payload { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset DueAt { get; set; }

    public int Attempts { get; set; }

    public string? LastError { get; set; }

    public Guid? LeaseId { get; set; }

    public string? LeaseOwner { get; set; }

    public DateTimeOffset? LeaseExpiresAt { get; set; }

    public static OutboxMessageRow From(OutboxMessage message) => new()
    {
        Id = message.Id,
        WorkflowId = message.WorkflowId,
        MessageName = message.MessageName,
        TraceParent = message.TraceParent,
        TraceState = message.TraceState,
        Payload = message.Payload,
        CreatedAt = message.CreatedAt.ToUniversalTime(),
        DueAt = message.DueAt.ToUniversalTime(),
        Attempts = message.Attempts,
        LastError = message.LastError,
        LeaseId = message.Lease?.Id,
        LeaseOwner = message.Lease?.Owner,
        LeaseExpiresAt = message.Lease?.ExpiresAt.ToUniversalTime(),
    };

    public OutboxMessage ToMessage() => new()
    {
        Id = Id,
        WorkflowId = WorkflowId,
        MessageName = MessageName,
        TraceParent = TraceParent,
        TraceState = TraceState,
        Payload = Payload,
        CreatedAt = CreatedAt,
        DueAt = DueAt,
        Attempts = Attempts,
        LastError = LastError,
        Lease = LeaseId is { } leaseId
            ? new MessageLease
            {
                MessageId = Id,
                Id = leaseId,
                Owner = LeaseOwner ?? string.Empty,
                ExpiresAt = LeaseExpiresAt ?? DueAt,
            }
            : null,
    };
}
