using Varig.Storage;

namespace Varig.Testing;

internal sealed class StoredRun(WorkflowRun run, long number)
{
    public long Number { get; } = number;

    public WorkflowRun Run { get; set; } = run;

    public Dictionary<string, JournalEntry> Journal { get; } = new(StringComparer.Ordinal);

    public IReadOnlyList<EventWait> Waits { get; set; } = [];
}
