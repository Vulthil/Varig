using Microsoft.Extensions.Logging;

namespace Varig.Npgsql;

internal static partial class Log
{
    [LoggerMessage(
        EventId = 101,
        Level = LogLevel.Warning,
        Message = "The listener for due workflow runs lost its PostgreSQL connection. It listens again in {ReconnectDelay}; until then the worker finds due runs by polling.")]
    public static partial void ListenerFailed(ILogger logger, Exception exception, TimeSpan reconnectDelay);
}
