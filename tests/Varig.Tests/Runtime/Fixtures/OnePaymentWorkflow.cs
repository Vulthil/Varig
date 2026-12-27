using Varig.Shared;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class OnePaymentWorkflow : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        var received = await context.WaitForEventAsync<PaymentReceived>("payment", input, PaymentWorkflow.Timeout);
        await context.SleepAsync("settle", PaymentWorkflow.SettleTime);
        return received is null ? "timed out" : $"paid {received.Amount}";
    }
}
