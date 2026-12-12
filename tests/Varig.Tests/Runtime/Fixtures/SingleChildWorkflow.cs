namespace Varig.Tests.Runtime.Fixtures;

internal sealed class SingleChildWorkflow : Workflow<ChildRequest, string>
{
    public override async Task<string> RunAsync(ChildRequest input, IWorkflowContext context)
    {
        try
        {
            return await context.RunChildAsync<ProvisionChildWorkflow, string>("child", input);
        }
        catch (ChildWorkflowFailedException exception)
        {
            return $"caught {exception.ChildWorkflowId}: {exception.Error?.Type}";
        }
    }
}
