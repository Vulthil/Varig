using System.Diagnostics;
using Varig.Storage;

namespace Varig.Runtime;

internal sealed class ExecutionTelemetry : IDisposable
{
    private const string CompletedOutcome = "completed";
    private const string FailedOutcome = "failed";
    private const string CanceledOutcome = "canceled";
    private const string ParkedOutcome = "parked";
    private const string InterruptedOutcome = "interrupted";

    private readonly WorkflowRun _run;
    private readonly VarigMetrics _metrics;
    private readonly TimeProvider _timeProvider;
    private readonly Activity? _activity;
    private readonly long _startedAt;

    // An execution counts as interrupted until the engine records that it finished or parked.
    private string _outcome = InterruptedOutcome;

    public ExecutionTelemetry(WorkflowRun run, VarigMetrics metrics, TimeProvider timeProvider)
    {
        _run = run;
        _metrics = metrics;
        _timeProvider = timeProvider;
        _activity = WorkflowTracing.StartExecution(run);
        _startedAt = timeProvider.GetTimestamp();
        metrics.ExecutionStarted(run.WorkflowName);
    }

    public void StepAttempted(TimeSpan elapsed, Exception? exception) =>
        _metrics.StepAttempted(_run.WorkflowName, elapsed, exception);

    public void TookEvent(WorkflowEvent workflowEvent) => WorkflowTracing.LinkEvent(_activity, workflowEvent);

    public void Parked() => _outcome = ParkedOutcome;

    public void Completed(DateTimeOffset finishedAt) => Finish(CompletedOutcome, finishedAt);

    public void Canceled(DateTimeOffset finishedAt) => Finish(CanceledOutcome, finishedAt);

    public void Failed(Exception exception, DateTimeOffset finishedAt)
    {
        WorkflowTracing.RecordException(_activity, exception);
        Finish(FailedOutcome, finishedAt);
    }

    // A shutdown stops the execution as planned, so only another interruption marks the span as an error.
    public void Interrupted(Exception interruption)
    {
        if (interruption is not OperationCanceledException)
        {
            WorkflowTracing.RecordException(_activity, interruption);
        }
    }

    public void Dispose()
    {
        _activity?.SetTag(TelemetryTags.ExecutionOutcome, _outcome);
        _metrics.ExecutionEnded(_run.WorkflowName, _outcome, _timeProvider.GetElapsedTime(_startedAt));
        _activity?.Dispose();
    }

    private void Finish(string outcome, DateTimeOffset finishedAt)
    {
        _outcome = outcome;
        _metrics.RunFinished(_run.WorkflowName, outcome, finishedAt - _run.CreatedAt);
    }
}
