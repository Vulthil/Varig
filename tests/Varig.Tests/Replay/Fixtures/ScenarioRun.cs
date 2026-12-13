using Varig.Storage;

namespace Varig.Tests.Replay.Fixtures;

internal sealed record ScenarioRun(
    WorkflowRun Run,
    IReadOnlyList<JournalEntry> Journal,
    IReadOnlyDictionary<string, int> StepRuns,
    IReadOnlyList<string> SentMessageIds,
    int WriteCount,
    StoreWrite? CrashedWrite);
