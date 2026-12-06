namespace Varig.Tests.Runtime.Fixtures;

internal sealed class OrderWorkflow(SideEffects effects) : Workflow<OrderInput, OrderResult>
{
    public override async Task<OrderResult> RunAsync(OrderInput input, IWorkflowContext context)
    {
        var reservationId = await context.StepAsync("reserve", _ =>
        {
            effects.Record("reserve");
            return Task.FromResult($"reservation-{input.OrderId}");
        });

        await context.StepAsync("charge", step =>
        {
            effects.Record($"charge {step.IdempotencyKey}");
            return Task.CompletedTask;
        });

        return new OrderResult(reservationId);
    }
}
