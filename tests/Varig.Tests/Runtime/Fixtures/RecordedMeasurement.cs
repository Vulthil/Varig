namespace Varig.Tests.Runtime.Fixtures;

internal sealed record RecordedMeasurement(double Value, IReadOnlyDictionary<string, object?> Tags);
