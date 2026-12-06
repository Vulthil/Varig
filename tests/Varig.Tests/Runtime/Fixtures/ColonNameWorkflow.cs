namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ColonNameWorkflow : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await context.StepAsync("send:email", _ => Task.CompletedTask);
        return "done";
    }
}
