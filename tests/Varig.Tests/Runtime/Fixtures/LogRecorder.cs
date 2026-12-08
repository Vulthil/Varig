using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class LogRecorder : ILoggerFactory, ILogger
{
    private readonly ConcurrentQueue<RecordedLog> _logs = new();

    public IReadOnlyList<RecordedLog> Logs => [.. _logs];

    public ILogger CreateLogger(string categoryName) => this;

    public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        _logs.Enqueue(new RecordedLog(logLevel, eventId, formatter(state, exception)));

    public void Dispose()
    {
    }
}
