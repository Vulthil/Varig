namespace Varig.Tests.Runtime.Fixtures;

internal sealed class DuplicateNameWorkflow : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await context.StepAsync("send", _ => Task.CompletedTask);
        await context.StepAsync("send", _ => Task.CompletedTask);
        return "done";
    }
}
