namespace Varig.Tests.Runtime.Fixtures;

[WorkflowVersion(2)]
internal sealed class ShippingWorkflowVersion2(SideEffects effects) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await context.StepAsync("charge", _ => Record("charge"));
        await context.SleepAsync("cooling-off", TimeSpan.FromDays(1));
        if (context.WorkflowVersion >= 2)
        {
            await context.StepAsync("ship-express", _ => Record("ship-express"));
            return "shipped express";
        }

        await context.StepAsync("ship", _ => Record("ship"));
        return "shipped";
    }

    private Task Record(string call)
    {
        effects.Record(call);
        return Task.CompletedTask;
    }
}
