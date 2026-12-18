using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Varig.Shared;

namespace Varig.RabbitMq.Tests.Fixtures;

internal sealed class ActivityRecorder : IDisposable
{
    private readonly ConcurrentQueue<Activity> _stopped = new();
    private readonly Channel<Activity> _stops = Channel.CreateUnbounded<Activity>();
    private readonly ActivityListener _listener;

    public ActivityRecorder(params string[] otherSources)
    {
        Root = new Activity("test");
        Root.SetIdFormat(ActivityIdFormat.W3C);
        Root.Start();
        Root.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        var traceId = Root.TraceId;
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == VarigTelemetry.ActivitySourceName || otherSources.Contains(source.Name),

            // Tests run at the same time, so the listener creates only the spans of this test's trace, and the runs of
            // the other tests keep no trace.
            Sample = (ref ActivityCreationOptions<ActivityContext> options) => options.TraceId == traceId
                ? ActivitySamplingResult.AllDataAndRecorded
                : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                _stopped.Enqueue(activity);
                _stops.Writer.TryWrite(activity);
            },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public Activity Root { get; }

    public IReadOnlyList<Activity> Named(string displayName) =>
        [.. _stopped.Where(activity => activity.DisplayName == displayName)];

    public Activity Single(string displayName) => Named(displayName).ShouldHaveSingleItem();

    // The consumer stops its span after it settles the delivery, which is after the client received the event.
    public async Task<Activity> WaitForAsync(string displayName)
    {
        while (true)
        {
            var activity = await _stops.Reader.ReadAsync(TestContext.Current.CancellationToken).WithinHangGuard();
            if (activity.DisplayName == displayName)
            {
                return activity;
            }
        }
    }

    public void Dispose()
    {
        Root.Dispose();
        _listener.Dispose();
    }
}
