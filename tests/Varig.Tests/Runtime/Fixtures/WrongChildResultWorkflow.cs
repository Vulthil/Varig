namespace Varig.Tests.Runtime.Fixtures;

internal sealed class WrongChildResultWorkflow : Workflow<ChildRequest, int>
{
    public override Task<int> RunAsync(ChildRequest input, IWorkflowContext context) =>
        context.RunChildAsync<ProvisionChildWorkflow, int>("child", input);
}
