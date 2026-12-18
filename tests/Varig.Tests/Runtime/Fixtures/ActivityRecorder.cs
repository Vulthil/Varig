using System.Collections.Concurrent;
using System.Diagnostics;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ActivityRecorder : IDisposable
{
    private readonly ConcurrentQueue<Activity> _stopped = new();
    private readonly ActivityListener _listener;

    public ActivityRecorder()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == VarigTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = _stopped.Enqueue,
        };
        ActivitySource.AddActivityListener(_listener);
        Root = new Activity("test");
        Root.SetIdFormat(ActivityIdFormat.W3C);
        Root.Start();
        Root.ActivityTraceFlags = ActivityTraceFlags.Recorded;
    }

    public Activity Root { get; }

    // Tests run at the same time and share the activity source, so a test sees only the spans of its own trace.
    public IReadOnlyList<Activity> Named(string displayName) =>
        [.. _stopped.Where(activity => activity.TraceId == Root.TraceId && activity.DisplayName == displayName)];

    public Activity Single(string displayName) => Named(displayName).ShouldHaveSingleItem();

    public void Dispose()
    {
        Root.Dispose();
        _listener.Dispose();
    }
}
