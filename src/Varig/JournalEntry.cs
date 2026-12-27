namespace Varig;

/// <summary>The journal's record of one durable operation of a run. A replay reads it instead of repeating the operation.</summary>
public sealed record JournalEntry
{
    /// <summary>Gets the operation's name, which is unique within the run.</summary>
    /// <value>The name the workflow code gave the operation.</value>
    public required string Name { get; init; }

    /// <summary>Gets the kind of operation.</summary>
    /// <value>A step, a timer, or an event wait.</value>
    public required JournalEntryKind Kind { get; init; }

    /// <summary>Gets how far the operation has come.</summary>
    /// <value>The operation's status.</value>
    public JournalEntryStatus Status { get; init; }

    /// <summary>Gets when the run first reached the operation.</summary>
    /// <value>The start time. Timers and waits count their duration from it.</value>
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>Gets the number of the step's current or last attempt.</summary>
    /// <value>Starts at 1 for a step; 0 for a timer or a wait.</value>
    public int Attempt { get; init; }

    /// <summary>Gets when a started operation is due: a timer's end, a wait's timeout, or a step's next retry.</summary>
    /// <value>The due time; <see langword="null"/> when nothing is scheduled.</value>
    public DateTimeOffset? DueAt { get; init; }

    /// <summary>Gets when the operation completed or failed.</summary>
    /// <value>The finish time; <see langword="null"/> while the operation is started.</value>
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>Gets the serialized result: a step's return value, or the event a wait received.</summary>
    /// <value>
    /// JSON; <see langword="null"/> for a step without a result, a timer, or a wait that timed out. A wait for any of
    /// several events keeps the event's name with the event: <c>{"$varig.event":"PaymentReceived","payload":{...}}</c>.
    /// </value>
    public string? Result { get; init; }

    /// <summary>Gets the id of the event that completed a wait.</summary>
    /// <value>The event id; <see langword="null"/> unless a wait received an event.</value>
    public Guid? EventId { get; init; }

    /// <summary>Gets the error of the step's last failed attempt.</summary>
    /// <value>The error; <see langword="null"/> unless an attempt failed.</value>
    public WorkflowError? Error { get; init; }
}
