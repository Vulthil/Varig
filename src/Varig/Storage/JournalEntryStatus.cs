namespace Varig.Storage;

/// <summary>How far a journaled operation has come.</summary>
public enum JournalEntryStatus
{
    /// <summary>
    /// The operation has begun and not finished: a step attempt is running or waits for its retry, a timer is not due,
    /// or a wait has neither received its event nor timed out.
    /// </summary>
    Started = 0,

    /// <summary>
    /// The operation finished: a step returned, a timer became due, or a wait received its event or timed out.
    /// </summary>
    Completed = 1,

    /// <summary>A step failed for good: it threw, and its retry policy allows no more attempts.</summary>
    Failed = 2,
}
