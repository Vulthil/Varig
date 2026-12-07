using Onboarding.Services;

namespace Onboarding.Tests.Fakes;

internal sealed class FakeProvisioning : IProvisioning
{
    public List<string> Provisioned { get; } = [];

    public List<string> Deprovisioned { get; } = [];

    public Task<string> ProvisionAsync(string customerId, string plan, string idempotencyKey, CancellationToken cancellationToken)
    {
        var serviceId = $"service-{customerId}";
        Provisioned.Add(serviceId);
        return Task.FromResult(serviceId);
    }

    public Task DeprovisionAsync(string serviceId, string idempotencyKey, CancellationToken cancellationToken)
    {
        Deprovisioned.Add(serviceId);
        return Task.CompletedTask;
    }
}
