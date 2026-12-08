using Microsoft.Extensions.Logging;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed record RecordedLog(LogLevel Level, EventId EventId, string Message);
