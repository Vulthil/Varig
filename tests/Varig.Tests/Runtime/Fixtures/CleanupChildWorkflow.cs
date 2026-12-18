namespace Varig.Tests.Runtime.Fixtures;

internal sealed class CleanupChildWorkflow : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        try
        {
            await context.SleepAsync("wait", TimeSpan.FromDays(1));
            return "slept";
        }
        catch (WorkflowCanceledException)
        {
            await context.SleepAsync("grace", TimeSpan.FromMinutes(5));
            return await context.RunChildAsync<ProvisionChildWorkflow, string>("cleanup", new ChildRequest(input));
        }
    }
}
