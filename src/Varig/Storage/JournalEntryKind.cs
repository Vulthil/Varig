namespace Varig.Storage;

/// <summary>The kind of durable operation a journal entry records.</summary>
public enum JournalEntryKind
{
    /// <summary>A step: a unit of side-effecting work.</summary>
    Step = 0,

    /// <summary>A durable timer.</summary>
    Timer = 1,

    /// <summary>A wait for an event.</summary>
    EventWait = 2,

    /// <summary>A child workflow run: its start, and then the wait for its result.</summary>
    ChildWorkflow = 3,

    /// <summary>A message the run sent through the outbox.</summary>
    Message = 4,
}
