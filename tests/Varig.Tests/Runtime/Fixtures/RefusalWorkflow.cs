using Varig.Shared;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class RefusalWorkflow : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        var received = await context.WaitForAnyEventAsync(
            "payment",
            [ExpectedEvent.Of<PaymentRefused>(input)],
            PaymentWorkflow.Timeout);
        await context.SleepAsync("settle", PaymentWorkflow.SettleTime);
        return received is PaymentRefused refused ? $"refused: {refused.Reason}" : "timed out";
    }
}
