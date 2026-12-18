namespace Varig.Runtime;

// Where a durable operation throws the run's WorkflowCanceledException. A journal entry that holds the operation's
// outcome replays it, so the cancel comes at the first operation that would do new work, and at the same operation in
// every replay.
internal enum CancelPoint
{
    // An undo action undoes work, also the work of a canceled run, so it never throws the cancel.
    Never,

    // A child start's journal entry stays Started until the child finishes, but the start is done once the entry exists.
    WithoutEntry,

    WithoutOutcome,
}
