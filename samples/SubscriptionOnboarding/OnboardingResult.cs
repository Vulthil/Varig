using System.Text.Json.Serialization;

namespace Onboarding;

/// <summary>How a <see cref="SubscriptionOnboarding"/> run ended.</summary>
/// <remarks>The store keeps the result by its name, so a new member in any position keeps old results readable.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<OnboardingResult>))]
public enum OnboardingResult
{
    /// <summary>The service is live, and the customer got the email at the end of the trial.</summary>
    Completed,

    /// <summary>The charge failed, so the service was deprovisioned.</summary>
    PaymentFailed,

    /// <summary>The provisioning system did not confirm the service in time, so the order was refunded and the service deprovisioned.</summary>
    ProvisioningTimedOut,
}
