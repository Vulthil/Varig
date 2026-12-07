namespace Onboarding;

/// <summary>The event the provisioning system sends when a service it provisioned is live.</summary>
/// <param name="ServiceId">The service that is live. It is also the event's correlation key.</param>
public sealed record ProvisionConfirmed(string ServiceId);
