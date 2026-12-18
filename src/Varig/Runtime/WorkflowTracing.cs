using System.Diagnostics;
using System.Reflection;
using Varig.Storage;

namespace Varig.Runtime;

internal static class WorkflowTracing
{
    // W3C asks every system to keep a tracestate of up to 512 characters, and lets it drop a longer one.
    private const int MaxTraceStateLength = 512;

    public static string? LibraryVersion { get; } = typeof(VarigTelemetry).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];

    public static ActivitySource Source { get; } = new(VarigTelemetry.ActivitySourceName, LibraryVersion);

    public static Activity? StartRun(string workflowName, string workflowId)
    {
        var activity = Source.StartActivity($"start {workflowName}", ActivityKind.Producer);
        activity?.SetTag(TelemetryTags.WorkflowName, workflowName);
        activity?.SetTag(TelemetryTags.WorkflowId, workflowId);
        return activity;
    }

    public static WorkflowRun WithCurrentTrace(WorkflowRun run)
    {
        if (Activity.Current is not { IdFormat: ActivityIdFormat.W3C } activity)
        {
            return run;
        }

        var traceState = activity.TraceStateString;
        return run with
        {
            TraceParent = activity.Id,
            TraceState = traceState is { Length: <= MaxTraceStateLength } ? traceState : null,
        };
    }

    // A run without a stored trace, such as one stored before Varig traced, joins the trace of the code that executes it.
    public static Activity? StartExecution(WorkflowRun run)
    {
        ActivityContext.TryParse(run.TraceParent, run.TraceState, isRemote: true, out var parent);
        var activity = Source.StartActivity($"execute {run.WorkflowName}", ActivityKind.Consumer, parent);
        activity?.SetTag(TelemetryTags.WorkflowName, run.WorkflowName);
        activity?.SetTag(TelemetryTags.WorkflowId, run.Id);
        activity?.SetTag(TelemetryTags.WorkflowVersion, run.WorkflowVersion);
        return activity;
    }

    public static Activity? StartStep(WorkflowRun run, string stepName, int attempt)
    {
        var activity = Source.StartActivity($"step {stepName}");
        activity?.SetTag(TelemetryTags.WorkflowName, run.WorkflowName);
        activity?.SetTag(TelemetryTags.WorkflowId, run.Id);
        activity?.SetTag(TelemetryTags.StepName, stepName);
        activity?.SetTag(TelemetryTags.StepAttempt, attempt);
        return activity;
    }

    public static void RecordException(Activity? activity, Exception exception)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error, exception.Message);
        activity.SetTag(TelemetryTags.ErrorType, exception.GetType().FullName);
        activity.AddException(exception);
    }
}
