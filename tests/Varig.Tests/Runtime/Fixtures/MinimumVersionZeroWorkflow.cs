namespace Varig.Tests.Runtime.Fixtures;

[WorkflowVersion(2, MinimumVersion = 0)]
internal sealed class MinimumVersionZeroWorkflow : Workflow<string, string>
{
    public override Task<string> RunAsync(string input, IWorkflowContext context) => Task.FromResult(input);
}
