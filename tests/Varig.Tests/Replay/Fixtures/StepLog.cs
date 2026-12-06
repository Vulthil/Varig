namespace Varig.Tests.Replay.Fixtures;

internal sealed class StepLog
{
    private readonly Dictionary<string, int> _runs = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, int> Runs => _runs;

    public void Record(StepContext step) => _runs[step.StepName] = _runs.GetValueOrDefault(step.StepName) + 1;
}
