using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class MetricRecorder : IMeterFactory
{
    private readonly ConcurrentQueue<(string Instrument, RecordedMeasurement Measurement)> _measurements = new();
    private readonly ConcurrentBag<Meter> _meters = [];
    private readonly MeterListener _listener = new();

    public MetricRecorder()
    {
        // Tests run at the same time and share the meter name, so the recorder hears only the meters it created.
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Scope == this)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument, value, tags));
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Record(instrument, value, tags));
        _listener.Start();
    }

    public IReadOnlyList<RecordedMeasurement> Measurements(string instrumentName) =>
        [.. _measurements.Where(recorded => recorded.Instrument == instrumentName).Select(recorded => recorded.Measurement)];

    public Meter Create(MeterOptions options)
    {
        var meter = new Meter(new MeterOptions(options.Name) { Version = options.Version, Tags = options.Tags, Scope = this });
        _meters.Add(meter);
        return meter;
    }

    public void Dispose()
    {
        _listener.Dispose();
        foreach (var meter in _meters)
        {
            meter.Dispose();
        }
    }

    private void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags) =>
        _measurements.Enqueue((instrument.Name, new RecordedMeasurement(value, new Dictionary<string, object?>(tags.ToArray()))));
}
