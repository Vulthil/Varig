namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ChildWaitCatchWorkflow : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        var child = await context.StartChildAsync<ProvisionChildWorkflow, string>(
            "child",
            new ChildRequest(input, WaitsForConfirmation: true));
        try
        {
            return await child.GetResultAsync();
        }
        catch (WorkflowCanceledException)
        {
            return "canceled while waiting";
        }
    }
}
