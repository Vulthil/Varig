namespace Varig.Tests.Runtime.Fixtures;

[WorkflowVersion(0)]
internal sealed class VersionZeroWorkflow : Workflow<string, string>
{
    public override Task<string> RunAsync(string input, IWorkflowContext context) => Task.FromResult(input);
}
