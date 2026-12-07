using System.Security.Cryptography;
using System.Text;

namespace Onboarding.Services;

/// <summary>Stands in for a provisioning system: it logs each call.</summary>
public sealed class SimulatedProvisioning(ILogger<SimulatedProvisioning> logger) : IProvisioning
{
    public Task<string> ProvisionAsync(string customerId, string plan, string idempotencyKey, CancellationToken cancellationToken)
    {
        // A real provisioning system returns the same service for the same key. A hash of the key does that without a database.
        var serviceId = "svc-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey)))[..8];
        logger.LogInformation(
            "Provisioned service {ServiceId} on plan {Plan} for customer {CustomerId}. It waits for a confirmation.",
            serviceId,
            plan,
            customerId);
        return Task.FromResult(serviceId);
    }

    public Task DeprovisionAsync(string serviceId, string idempotencyKey, CancellationToken cancellationToken)
    {
        logger.LogInformation("Deprovisioned service {ServiceId}.", serviceId);
        return Task.CompletedTask;
    }
}
