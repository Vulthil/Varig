namespace Onboarding.Services;

/// <summary>The payment provider.</summary>
/// <remarks>
/// A step can run more than once, so each call takes the step's idempotency key. The provider treats a second call with
/// the same key as the same request, so the customer is never charged twice.
/// </remarks>
public interface IPayments
{
    /// <summary>Charges the order for the plan.</summary>
    /// <exception cref="PaymentDeclinedException">The provider declined the charge.</exception>
    Task ChargeAsync(string orderId, string plan, string idempotencyKey, CancellationToken cancellationToken);

    Task RefundAsync(string orderId, string idempotencyKey, CancellationToken cancellationToken);
}
