namespace Onboarding.Services;

/// <summary>Stands in for a payment provider: it logs each call and accepts every charge.</summary>
public sealed class SimulatedPayments(ILogger<SimulatedPayments> logger) : IPayments
{
    public Task ChargeAsync(string orderId, string plan, string idempotencyKey, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Charged order {OrderId} for plan {Plan} with idempotency key {IdempotencyKey}.",
            orderId,
            plan,
            idempotencyKey);
        return Task.CompletedTask;
    }

    public Task RefundAsync(string orderId, string idempotencyKey, CancellationToken cancellationToken)
    {
        logger.LogInformation("Refunded order {OrderId}.", orderId);
        return Task.CompletedTask;
    }
}
