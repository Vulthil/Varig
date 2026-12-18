namespace Varig;

/// <summary>
/// Gives the names under which Varig reports its traces and metrics, so that an application turns them on without a
/// string of its own.
/// </summary>
/// <remarks>
/// <para>
/// Varig reports through the .NET <see cref="System.Diagnostics.ActivitySource"/> and
/// <see cref="System.Diagnostics.Metrics.Meter"/>, so the core needs no OpenTelemetry package. Add both names to the
/// application's OpenTelemetry setup:
/// </para>
/// <code>
/// builder.Services.AddOpenTelemetry()
///     .WithTracing(tracing => tracing.AddSource(VarigTelemetry.ActivitySourceName))
///     .WithMetrics(metrics => metrics.AddMeter(VarigTelemetry.MeterName));
/// </code>
/// <para>
/// A run keeps the trace context that was current when it was created, in <see cref="Storage.WorkflowRun.TraceParent"/>,
/// so every execution of the run is a span in the trace of the request that started it, also days later.
/// </para>
/// </remarks>
public static class VarigTelemetry
{
    /// <summary>
    /// The name of the activity source of Varig's spans: one for each start of a run, each execution of a run, and each
    /// attempt of a step.
    /// </summary>
    public const string ActivitySourceName = "Varig";

    /// <summary>
    /// The name of the meter of Varig's metrics: finished runs, run and execution durations, executions in progress, step
    /// attempts, and sent messages.
    /// </summary>
    public const string MeterName = "Varig";
}
