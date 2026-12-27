namespace Varig.Shared;

internal sealed class PaymentWorkflow : Workflow<string, string>
{
    public static readonly TimeSpan Timeout = TimeSpan.FromDays(3);
    public static readonly TimeSpan SettleTime = TimeSpan.FromHours(1);

    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        var outcome = await context.WaitForAnyEventAsync(
            "payment",
            [ExpectedEvent.Of<PaymentReceived>(input), ExpectedEvent.Of<PaymentRefused>(input)],
            Timeout);

        // The sleep makes the run replay the wait after it took its event.
        await context.SleepAsync("settle", SettleTime);
        return outcome switch
        {
            PaymentReceived received => $"paid {received.Amount}",
            PaymentRefused refused => $"refused: {refused.Reason}",
            _ => "timed out",
        };
    }
}
