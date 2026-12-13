namespace Varig.Tests.Runtime.Fixtures;

internal sealed class UnregisteredMessageWorkflow : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await context.SendAsync("note", new UnregisteredMessage(input));
        return input;
    }
}
