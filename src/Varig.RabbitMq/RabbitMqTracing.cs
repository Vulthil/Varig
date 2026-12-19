using System.Diagnostics;
using System.Reflection;
using System.Text;
using RabbitMQ.Client;

namespace Varig.RabbitMq;

internal static class RabbitMqTracing
{
    private const string EventNameTag = "varig.event.name";
    private const string MessageIdTag = "varig.message.id";
    private const string ErrorTypeTag = "error.type";

    // The core's source has the same name, so the one AddSource line that turns on Varig's spans turns on these too.
    public static ActivitySource Source { get; } = new(
        VarigTelemetry.ActivitySourceName,
        typeof(RabbitMqTracing).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]);

    // The relay's send span is current while the transport sends, so the receiving service continues the run's trace.
    // RabbitMQ.Client writes these headers only while something listens to its own spans.
    public static void InjectCurrentTrace(Dictionary<string, object?> headers)
    {
        if (Activity.Current is { } activity)
        {
            DistributedContextPropagator.Current.Inject(activity, headers, SetHeader);
        }
    }

    // While something listens to RabbitMQ.Client's own spans, its deliver span is current and already continues the
    // sender's trace, so the receive span is its child. Any other current activity came with the consumer's loop from
    // the code that started it, so the receive span continues the trace in the message's headers instead.
    public static Activity? StartReceive(string eventName, IReadOnlyBasicProperties properties)
    {
        var parent = Activity.Current?.Source.Name == RabbitMQActivitySource.SubscriberSourceName
            ? default
            : ExtractTrace(properties);
        var activity = Source.StartActivity($"receive {eventName}", ActivityKind.Consumer, parent);
        activity?.SetTag(EventNameTag, eventName);
        activity?.SetTag(MessageIdTag, properties.MessageId);
        return activity;
    }

    public static void RecordException(Activity? activity, Exception exception)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error, exception.Message);
        activity.SetTag(ErrorTypeTag, exception.GetType().FullName);
        activity.AddException(exception);
    }

    private static ActivityContext ExtractTrace(IReadOnlyBasicProperties properties)
    {
        DistributedContextPropagator.Current.ExtractTraceIdAndState(
            properties.Headers,
            GetHeader,
            out var traceParent,
            out var traceState);
        ActivityContext.TryParse(traceParent, traceState, isRemote: true, out var parent);
        return parent;
    }

    private static void SetHeader(object? carrier, string fieldName, string fieldValue) =>
        ((Dictionary<string, object?>)carrier!)[fieldName] = fieldValue;

    // RabbitMQ delivers a string header as the bytes of its UTF-8 text.
    private static void GetHeader(object? carrier, string fieldName, out string? fieldValue, out IEnumerable<string>? fieldValues)
    {
        fieldValues = null;
        fieldValue = carrier is IDictionary<string, object?> headers && headers.TryGetValue(fieldName, out var value) && value is byte[] bytes
            ? Encoding.UTF8.GetString(bytes)
            : null;
    }
}
