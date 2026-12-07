using Onboarding.Services;
using Varig;

namespace Onboarding;

/// <summary>
/// Onboards a new subscriber: provisions the service, charges the order, waits for the provisioning system to confirm
/// the service, and emails the customer when the trial ends. When the charge fails or the confirmation does not come,
/// it undoes the steps that already ran.
/// </summary>
public sealed class SubscriptionOnboarding(IProvisioning provisioning, IPayments payments, IEmailSender emailSender)
    : Workflow<OnboardingInput, OnboardingResult>
{
    private static readonly TimeSpan ConfirmationTimeout = TimeSpan.FromHours(2);

    private static readonly RetryPolicy Retry = RetryPolicy.Exponential(maxAttempts: 5);

    // A declined card stays declined, so only the other failures get another attempt.
    private static readonly RetryPolicy RetryUnlessDeclined =
        Retry with { ShouldRetry = exception => exception is not PaymentDeclinedException };

    public override async Task<OnboardingResult> RunAsync(OnboardingInput input, IWorkflowContext context)
    {
        var serviceId = await context.StepAsync(
            "provision",
            step => provisioning.ProvisionAsync(input.CustomerId, input.Plan, step.IdempotencyKey, step.CancellationToken),
            Retry);

        try
        {
            await context.StepAsync(
                "charge",
                step => payments.ChargeAsync(input.OrderId, input.Plan, step.IdempotencyKey, step.CancellationToken),
                RetryUnlessDeclined);
        }
        catch (StepFailedException)
        {
            await DeprovisionAsync(context, serviceId);
            return OnboardingResult.PaymentFailed;
        }

        var confirmation = await context.WaitForEventAsync<ProvisionConfirmed>(
            "provision-confirmed",
            correlationKey: serviceId,
            timeout: ConfirmationTimeout);
        if (confirmation is null)
        {
            await context.StepAsync(
                "refund",
                step => payments.RefundAsync(input.OrderId, step.IdempotencyKey, step.CancellationToken),
                Retry);
            await DeprovisionAsync(context, serviceId);
            return OnboardingResult.ProvisioningTimedOut;
        }

        await context.SleepAsync("trial-period", input.TrialPeriod);

        await context.StepAsync(
            "trial-ending-email",
            step => emailSender.SendTrialEndingAsync(input.CustomerId, input.Plan, step.IdempotencyKey, step.CancellationToken),
            Retry);

        return OnboardingResult.Completed;
    }

    private Task DeprovisionAsync(IWorkflowContext context, string serviceId) =>
        context.StepAsync(
            "deprovision",
            step => provisioning.DeprovisionAsync(serviceId, step.IdempotencyKey, step.CancellationToken),
            Retry);
}
