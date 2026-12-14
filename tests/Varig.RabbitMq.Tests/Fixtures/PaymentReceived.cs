namespace Varig.RabbitMq.Tests.Fixtures;

internal sealed record PaymentReceived(string OrderId, decimal Amount);
