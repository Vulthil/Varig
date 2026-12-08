namespace Varig.Tests.Runtime.Fixtures;

[WorkflowVersion(3, MinimumVersion = 2)]
internal sealed class ShippingWorkflowVersion3(SideEffects effects) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await context.StepAsync("charge", _ => Record("charge"));
        await context.SleepAsync("cooling-off", TimeSpan.FromDays(1));
        if (context.WorkflowVersion >= 3)
        {
            await context.StepAsync("ship-overnight", _ => Record("ship-overnight"));
            return "shipped overnight";
        }

        await context.StepAsync("ship-express", _ => Record("ship-express"));
        return "shipped express";
    }

    private Task Record(string call)
    {
        effects.Record(call);
        return Task.CompletedTask;
    }
}
