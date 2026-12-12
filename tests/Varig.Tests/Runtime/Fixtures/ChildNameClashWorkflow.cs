namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ChildNameClashWorkflow : Workflow<ChildRequest, string>
{
    public override async Task<string> RunAsync(ChildRequest input, IWorkflowContext context)
    {
        await context.StartChildAsync<ProvisionChildWorkflow, string>("child", input);
        return await context.StepAsync("child", _ => Task.FromResult("clash"));
    }
}
