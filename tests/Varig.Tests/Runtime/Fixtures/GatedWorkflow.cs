namespace Varig.Tests.Runtime.Fixtures;

internal sealed class GatedWorkflow(StepGate gate) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await context.StepAsync("gated", gate.PassAsync);
        return input;
    }
}
