namespace Onboarding.Services;

/// <summary>Sends emails to customers.</summary>
/// <remarks>
/// A step can run more than once, so each call takes the step's idempotency key. The sender sends one email per key.
/// </remarks>
public interface IEmailSender
{
    Task SendTrialEndingAsync(string customerId, string plan, string idempotencyKey, CancellationToken cancellationToken);
}
