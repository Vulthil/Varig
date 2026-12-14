namespace Varig.RabbitMq.Tests.Fixtures;

internal static class Orders
{
    public static async Task StartAsync(RabbitMqInstance instance, string orderId)
    {
        await instance.Client.StartAsync<OrderWorkflow>(orderId, orderId, TestContext.Current.CancellationToken);
        await instance.RunUntilIdleAsync(orderId);
    }

    // The run sends its message to the outbox once it is paid, so the transport has one message to send.
    public static async Task PayAsync(RabbitMqInstance instance, string orderId)
    {
        await StartAsync(instance, orderId);
        await instance.Client.PublishEventAsync(orderId, new PaymentReceived(orderId, 10), TestContext.Current.CancellationToken);
        await instance.RunUntilIdleAsync(orderId);
    }
}
