namespace Onboarding.Services;

/// <summary>Stands in for an email service: it logs each email instead of sending it.</summary>
public sealed class SimulatedEmailSender(ILogger<SimulatedEmailSender> logger) : IEmailSender
{
    public Task SendTrialEndingAsync(string customerId, string plan, string idempotencyKey, CancellationToken cancellationToken)
    {
        logger.LogInformation("Emailed customer {CustomerId}: the trial of plan {Plan} has ended.", customerId, plan);
        return Task.CompletedTask;
    }
}
