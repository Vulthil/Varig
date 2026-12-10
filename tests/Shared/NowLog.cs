namespace Varig.Shared;

internal sealed class NowLog
{
    public List<DateTimeOffset> Values { get; } = [];

    public void Record(DateTimeOffset now) => Values.Add(now);
}
