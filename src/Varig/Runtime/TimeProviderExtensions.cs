namespace Varig.Runtime;

internal static class TimeProviderExtensions
{
    // PostgreSQL and most other databases keep a time to the microsecond. A finer time would come back from the store
    // changed, so a replay would read another context.Now than the first execution saw.
    public static DateTimeOffset GetUtcNowInMicroseconds(this TimeProvider timeProvider)
    {
        var now = timeProvider.GetUtcNow();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }
}
