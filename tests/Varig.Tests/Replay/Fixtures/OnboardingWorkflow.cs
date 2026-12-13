namespace Varig.Tests.Replay.Fixtures;

internal sealed class OnboardingWorkflow(StepLog log) : Workflow<OnboardingInput, OnboardingOutcome>
{
    public override async Task<OnboardingOutcome> RunAsync(OnboardingInput input, IWorkflowContext context)
    {
        var compensation = new Compensation(context);
        var serviceId = await context.StepAsync(
            "provision",
            step =>
            {
                log.Record(step);
                return Task.FromResult($"service-{input.CustomerId}");
            });
        await context.SendAsync("welcome", new WelcomeMessage(input.CustomerId));
        compensation.Add(
            "deprovision",
            step =>
            {
                log.Record(step);
                return Task.CompletedTask;
            });

        try
        {
            await context.StepAsync(
                "charge",
                step =>
                {
                    log.Record(step);
                    return step.Attempt <= input.ChargeFailures
                        ? Task.FromException(new InvalidOperationException($"Charge attempt {step.Attempt} was declined."))
                        : Task.CompletedTask;
                },
                RetryPolicy.Fixed(maxAttempts: 2, TimeSpan.FromMinutes(1)));
        }
        catch (StepFailedException) when (input.Compensate)
        {
            await compensation.CompensateAsync();
            return new OnboardingOutcome("cancelled", serviceId);
        }

        var confirmed = await context.WaitForEventAsync<ServiceConfirmed>("confirmation", serviceId, TimeSpan.FromHours(2));
        await context.SleepAsync("trial-period", TimeSpan.FromDays(14));
        await context.StepAsync(
            "trial-ending-email",
            step =>
            {
                log.Record(step);
                return Task.CompletedTask;
            });

        return new OnboardingOutcome(confirmed?.Status ?? "unconfirmed", serviceId);
    }
}
