namespace Varig.RabbitMq.Tests.Fixtures;

internal sealed record ReceivedEvent(object Event, string? MessageId);
