namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ProvisionChildWorkflow(SideEffects sideEffects) : Workflow<ChildRequest, string>
{
    public override async Task<string> RunAsync(ChildRequest input, IWorkflowContext context)
    {
        if (input.WaitsForConfirmation)
        {
            await context.WaitForEventAsync<ProvisionConfirmed>("confirmed", input.Key, TimeSpan.FromHours(1));
        }

        return await context.StepAsync(
            "provision",
            step =>
            {
                sideEffects.Record($"provision {step.IdempotencyKey}");
                return input.Fails
                    ? Task.FromException<string>(new InvalidOperationException($"{input.Key} is out of stock."))
                    : Task.FromResult($"provisioned {input.Key}");
            });
    }
}
