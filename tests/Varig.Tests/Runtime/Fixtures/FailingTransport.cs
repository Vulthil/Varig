using System.Diagnostics;
using Varig.Messaging;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class FailingTransport(TimeProvider timeProvider) : IMessageTransport
{
    public int Failures { get; set; }

    public List<DateTimeOffset> Attempts { get; } = [];

    public List<OutgoingMessage> Sent { get; } = [];

    public List<Activity?> Activities { get; } = [];

    public Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        Attempts.Add(timeProvider.GetUtcNow());
        Activities.Add(Activity.Current);
        if (Failures > 0)
        {
            Failures--;
            return Task.FromException(new TimeoutException("The broker is down."));
        }

        Sent.Add(message);
        return Task.CompletedTask;
    }
}
