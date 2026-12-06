namespace Varig.Testing;

/// <summary>When a simulated crash happens, relative to the save of an operation's journal entry.</summary>
public enum CrashPoint
{
    /// <summary>
    /// The instance crashes before the entry is saved: the operation's work may have happened, but the journal does not
    /// know it, so the replay does the work again.
    /// </summary>
    BeforeSave = 0,

    /// <summary>The instance crashes right after the entry is saved, so the replay reads the operation from the journal.</summary>
    AfterSave = 1,
}
