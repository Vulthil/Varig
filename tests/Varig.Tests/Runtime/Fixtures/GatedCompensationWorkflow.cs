namespace Varig.Tests.Runtime.Fixtures;

internal sealed class GatedCompensationWorkflow(StepGate gate) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        var compensation = new Compensation(context);
        await context.StepAsync("book", gate.PassAsync);
        compensation.Add("unbook", _ => Task.CompletedTask);
        await context.StepAsync("confirm", _ => Task.CompletedTask);
        return input;
    }
}
