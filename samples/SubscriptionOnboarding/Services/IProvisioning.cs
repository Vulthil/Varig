namespace Onboarding.Services;

/// <summary>The system that creates the customer's service.</summary>
/// <remarks>
/// A step can run more than once, so each call takes the step's idempotency key. The system treats a second call with
/// the same key as the same request.
/// </remarks>
public interface IProvisioning
{
    Task<string> ProvisionAsync(string customerId, string plan, string idempotencyKey, CancellationToken cancellationToken);

    Task DeprovisionAsync(string serviceId, string idempotencyKey, CancellationToken cancellationToken);
}
