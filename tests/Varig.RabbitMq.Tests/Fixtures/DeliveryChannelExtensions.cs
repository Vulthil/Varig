using System.Threading.Channels;
using Varig.Shared;

namespace Varig.RabbitMq.Tests.Fixtures;

internal static class DeliveryChannelExtensions
{
    public static Task<DeliveredMessage> ReadOneAsync(this Channel<DeliveredMessage> deliveries) =>
        deliveries.Reader.ReadAsync(TestContext.Current.CancellationToken).WithinHangGuard();
}
