using Onboarding.Services;

namespace Onboarding.Tests.Fakes;

internal sealed class FakePayments : IPayments
{
    public bool DeclineCharges { get; set; }

    public int ChargeOutages { get; set; }

    public List<string> ChargeIdempotencyKeys { get; } = [];

    public List<string> Refunded { get; } = [];

    public Task ChargeAsync(string orderId, string plan, string idempotencyKey, CancellationToken cancellationToken)
    {
        ChargeIdempotencyKeys.Add(idempotencyKey);
        if (DeclineCharges)
        {
            return Task.FromException(new PaymentDeclinedException($"The charge for order {orderId} was declined."));
        }

        if (ChargeOutages > 0)
        {
            ChargeOutages--;
            return Task.FromException(new HttpRequestException("The payment provider is not available."));
        }

        return Task.CompletedTask;
    }

    public Task RefundAsync(string orderId, string idempotencyKey, CancellationToken cancellationToken)
    {
        Refunded.Add(orderId);
        return Task.CompletedTask;
    }
}
