namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ConfirmationWorkflow : Workflow<ConfirmationInput, string>
{
    public override async Task<string> RunAsync(ConfirmationInput input, IWorkflowContext context)
    {
        if (input.DelayBeforeWait > TimeSpan.Zero)
        {
            await context.SleepAsync("delay", input.DelayBeforeWait);
        }

        var confirmed = await context.WaitForEventAsync<ProvisionConfirmed>(
            "confirmed",
            input.ServiceId,
            TimeSpan.FromHours(2));

        return confirmed?.Status ?? "timed-out";
    }
}
