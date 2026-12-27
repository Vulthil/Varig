namespace Varig.Shared;

internal sealed class FulfilmentWorkflow : Workflow<string, string>
{
    // Either event can come first, so both start the run.
    public static VarigBuilder Register(VarigBuilder varig) => varig
        .AddEvent<OrderConfirmed>(confirmed => confirmed.OrderId)
        .AddEvent<OrderPaid>(paid => paid.OrderId)
        .StartOnEvent<OrderConfirmed, FulfilmentWorkflow>(confirmed => confirmed.OrderId, confirmed => confirmed.OrderId)
        .StartOnEvent<OrderPaid, FulfilmentWorkflow>(paid => paid.OrderId, paid => paid.OrderId)
        .AddWorkflow<FulfilmentWorkflow>();

    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        OrderConfirmed? confirmed = null;
        OrderPaid? paid = null;
        var taken = 0;
        while (confirmed is null || paid is null)
        {
            taken++;
            switch (await context.WaitForAnyEventAsync(
                $"event-{taken}",
                [ExpectedEvent.Of<OrderConfirmed>(input), ExpectedEvent.Of<OrderPaid>(input)],
                TimeSpan.FromDays(1)))
            {
                case OrderConfirmed value:
                    confirmed = value;
                    break;
                case OrderPaid value:
                    paid = value;
                    break;
                default:
                    return "timed out";
            }
        }

        return $"{input} paid {paid.Amount} after {taken} events";
    }
}
