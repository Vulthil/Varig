using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Varig.Runtime;

internal sealed class VarigMetrics : IDisposable
{
    // A run can wait for days, so its buckets reach from a second to a month.
    private static readonly double[] RunDurationBuckets = [1, 10, 60, 300, 900, 3600, 21600, 86400, 604800, 2592000];

    // A step or an execution calls services, so its buckets reach from milliseconds to minutes.
    private static readonly double[] CallDurationBuckets = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 300];

    private readonly Meter? _ownedMeter;
    private readonly Counter<long> _runsFinished;
    private readonly Histogram<double> _runDuration;
    private readonly Histogram<double> _executionDuration;
    private readonly UpDownCounter<long> _activeExecutions;
    private readonly Histogram<double> _stepDuration;
    private readonly Counter<long> _messagesSent;

    public VarigMetrics(IMeterFactory? meterFactory)
    {
        var options = new MeterOptions(VarigTelemetry.MeterName) { Version = WorkflowTracing.LibraryVersion };
        var meter = meterFactory?.Create(options) ?? (_ownedMeter = new Meter(options));
        _runsFinished = meter.CreateCounter<long>(
            "varig.run.finished",
            "{run}",
            "The runs that completed, failed or were canceled.");
        _runDuration = meter.CreateHistogram(
            "varig.run.duration",
            "s",
            "The time from the creation of a run to its finish.",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = RunDurationBuckets });
        _executionDuration = meter.CreateHistogram(
            "varig.execution.duration",
            "s",
            "The time of one execution of a run, from its lease to where it finished, parked or stopped.",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = CallDurationBuckets });
        _activeExecutions = meter.CreateUpDownCounter<long>(
            "varig.execution.active",
            "{execution}",
            "The executions of runs that are in progress on this instance.");
        _stepDuration = meter.CreateHistogram(
            "varig.step.duration",
            "s",
            "The time of one attempt of a step.",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = CallDurationBuckets });
        _messagesSent = meter.CreateCounter<long>(
            "varig.message.sent",
            "{message}",
            "The outbox messages that the relay handed to the transport, or tried to.");
    }

    public void ExecutionStarted(string workflowName) =>
        _activeExecutions.Add(1, new KeyValuePair<string, object?>(TelemetryTags.WorkflowName, workflowName));

    public void ExecutionEnded(string workflowName, string outcome, TimeSpan elapsed)
    {
        _activeExecutions.Add(-1, new KeyValuePair<string, object?>(TelemetryTags.WorkflowName, workflowName));
        _executionDuration.Record(
            elapsed.TotalSeconds,
            new TagList { { TelemetryTags.WorkflowName, workflowName }, { TelemetryTags.ExecutionOutcome, outcome } });
    }

    public void RunFinished(string workflowName, string status, TimeSpan duration)
    {
        var tags = new TagList { { TelemetryTags.WorkflowName, workflowName }, { TelemetryTags.RunStatus, status } };
        _runsFinished.Add(1, tags);
        _runDuration.Record(duration.TotalSeconds, tags);
    }

    public void StepAttempted(string workflowName, TimeSpan elapsed, Exception? exception)
    {
        var tags = new TagList { { TelemetryTags.WorkflowName, workflowName } };
        if (exception is not null)
        {
            tags.Add(TelemetryTags.ErrorType, exception.GetType().FullName);
        }

        _stepDuration.Record(elapsed.TotalSeconds, tags);
    }

    public void MessageSent(string messageName, Exception? exception)
    {
        var tags = new TagList { { TelemetryTags.MessageName, messageName } };
        if (exception is not null)
        {
            tags.Add(TelemetryTags.ErrorType, exception.GetType().FullName);
        }

        _messagesSent.Add(1, tags);
    }

    public void Dispose() => _ownedMeter?.Dispose();
}
