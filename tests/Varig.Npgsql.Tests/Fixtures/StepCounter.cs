using System.Collections.Concurrent;

namespace Varig.Npgsql.Tests.Fixtures;

internal sealed class StepCounter
{
    private readonly ConcurrentDictionary<string, int> _runs = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, int> Runs => _runs;

    public void Record(StepContext step) => _runs.AddOrUpdate(step.IdempotencyKey, 1, static (_, count) => count + 1);
}
