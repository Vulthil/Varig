using Microsoft.Extensions.Logging;

namespace Varig.RabbitMq;

internal static partial class Log
{
    [LoggerMessage(
        EventId = 101,
        Level = LogLevel.Warning,
        Message = "The RabbitMQ consumer of queue '{QueueName}' could not start. It tries again in {Delay}.")]
    public static partial void ConsumerStartFailed(ILogger logger, Exception exception, string queueName, TimeSpan delay);

    [LoggerMessage(
        EventId = 102,
        Level = LogLevel.Warning,
        Message = "Message '{MessageId}' on queue '{QueueName}' came from exchange '{Exchange}', which carries no event that this application receives. It moves to the error queue.")]
    public static partial void UnknownExchange(ILogger logger, string? messageId, string queueName, string exchange);

    [LoggerMessage(
        EventId = 103,
        Level = LogLevel.Warning,
        Message = "Message '{MessageId}' from exchange '{Exchange}' is not an event that Varig can receive. It moves to the error queue.")]
    public static partial void EventRejected(ILogger logger, Exception exception, string? messageId, string exchange);

    [LoggerMessage(
        EventId = 104,
        Level = LogLevel.Warning,
        Message = "Message '{MessageId}' from exchange '{Exchange}' could not be received. It returns to the queue in {Delay}.")]
    public static partial void ReceiveFailed(ILogger logger, Exception exception, string? messageId, string exchange, TimeSpan delay);
}
