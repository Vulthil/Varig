using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ObservableTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
{
    private readonly Channel<TimeSpan> _createdTimers = Channel.CreateUnbounded<TimeSpan>();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        _createdTimers.Writer.TryWrite(dueTime);
        return timer;
    }

    public Task WaitForTimerAsync(TimeSpan dueTime, CancellationToken cancellationToken) =>
        ReadUntilTimerAsync(dueTime, cancellationToken).WithinHangGuard();

    private async Task ReadUntilTimerAsync(TimeSpan dueTime, CancellationToken cancellationToken)
    {
        TimeSpan created;
        do
        {
            created = await _createdTimers.Reader.ReadAsync(cancellationToken);
        }
        while (created != dueTime);
    }
}
