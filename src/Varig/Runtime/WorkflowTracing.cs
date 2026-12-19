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

    public static Activity? StartPublish(string eventName, string correlationKey)
    {
        var activity = Source.StartActivity($"publish {eventName}", ActivityKind.Producer);
        activity?.SetTag(TelemetryTags.EventName, eventName);
        activity?.SetTag(TelemetryTags.CorrelationKey, correlationKey);
        return activity;
    }

    public static Activity? StartSend(OutboxMessage message)
    {
        ActivityContext.TryParse(message.TraceParent, message.TraceState, isRemote: true, out var parent);
        var activity = Source.StartActivity($"send {message.MessageName}", ActivityKind.Producer, parent);
        activity?.SetTag(TelemetryTags.MessageName, message.MessageName);
        activity?.SetTag(TelemetryTags.MessageId, message.Id);
        activity?.SetTag(TelemetryTags.WorkflowId, message.WorkflowId);
        return activity;
    }

    public static WorkflowRun WithCurrentTrace(WorkflowRun run)
    {
        var (traceParent, traceState) = GetCurrentTrace();
        return run with { TraceParent = traceParent, TraceState = traceState };
    }

    public static OutboxMessage WithCurrentTrace(OutboxMessage message)
    {
        var (traceParent, traceState) = GetCurrentTrace();
        return message with { TraceParent = traceParent, TraceState = traceState };
    }

    public static WorkflowEvent WithCurrentTrace(WorkflowEvent workflowEvent)
    {
        var (traceParent, traceState) = GetCurrentTrace();
        return workflowEvent with { TraceParent = traceParent, TraceState = traceState };
    }

    // The event belongs to another trace than the run, so the execution links to it instead of taking it as a parent.
    public static void LinkEvent(Activity? activity, WorkflowEvent workflowEvent)
    {
        if (activity is not null
            && ActivityContext.TryParse(workflowEvent.TraceParent, workflowEvent.TraceState, isRemote: true, out var eventContext))
        {
            activity.AddLink(new ActivityLink(eventContext));
        }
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

    private static (string? TraceParent, string? TraceState) GetCurrentTrace()
    {
        if (Activity.Current is not { IdFormat: ActivityIdFormat.W3C } activity)
        {
            return (null, null);
        }

        var traceState = activity.TraceStateString;
        return (activity.Id, traceState is { Length: <= MaxTraceStateLength } ? traceState : null);
    }
}
