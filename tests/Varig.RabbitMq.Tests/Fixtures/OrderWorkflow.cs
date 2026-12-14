namespace Varig.RabbitMq.Tests.Fixtures;

internal sealed class OrderWorkflow : Workflow<string, decimal>
{
    public override async Task<decimal> RunAsync(string input, IWorkflowContext context)
    {
        var payment = await context.WaitForEventAsync<PaymentReceived>("payment", input, TimeSpan.FromDays(1));
        await context.SendAsync("ship", new ShipOrder(input));
        return payment?.Amount ?? 0;
    }
}
