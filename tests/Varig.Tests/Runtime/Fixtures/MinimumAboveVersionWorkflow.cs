namespace Varig.Tests.Runtime.Fixtures;

[WorkflowVersion(2, MinimumVersion = 3)]
internal sealed class MinimumAboveVersionWorkflow : Workflow<string, string>
{
    public override Task<string> RunAsync(string input, IWorkflowContext context) => Task.FromResult(input);
}
