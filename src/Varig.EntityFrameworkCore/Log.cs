using Microsoft.Extensions.Logging;

namespace Varig.EntityFrameworkCore;

internal static partial class Log
{
    [LoggerMessage(
        EventId = 201,
        Level = LogLevel.Warning,
        Message = "A save stored a new workflow run, but the notification that wakes the workers failed. The workers find the run when they next poll.")]
    public static partial void NewRunNotificationFailed(ILogger logger, Exception exception);
}
