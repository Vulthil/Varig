using Varig.Shared;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class OrderAndPaymentWorkflow : Workflow<string, string>
{
    public static readonly TimeSpan DelayBeforeWaits = TimeSpan.FromMinutes(10);

    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await context.SleepAsync("delay", DelayBeforeWaits);
        OrderPlaced? placed = null;
        PaymentReceived? payment = null;
        var taken = new List<string>();
        while (placed is null || payment is null)
        {
            switch (await context.WaitForAnyEventAsync(
                $"event-{taken.Count + 1}",
                [ExpectedEvent.Of<OrderPlaced>(input), ExpectedEvent.Of<PaymentReceived>(input)],
                TimeSpan.FromDays(1)))
            {
                case OrderPlaced value:
                    placed = value;
                    taken.Add($"placed {value.Product}");
                    break;
                case PaymentReceived value:
                    payment = value;
                    taken.Add($"paid {value.Amount}");
                    break;
                default:
                    return "timed out";
            }
        }

        return string.Join(", ", taken);
    }
}
