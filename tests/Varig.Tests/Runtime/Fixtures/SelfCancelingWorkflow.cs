namespace Varig.Tests.Runtime.Fixtures;

internal sealed class SelfCancelingWorkflow(IWorkflowClient client) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await context.StepAsync("request-cancel", step => client.CancelAsync(step.WorkflowId, input, step.CancellationToken));
        await context.SleepAsync("wait", TimeSpan.FromDays(1));
        return "slept";
    }
}
