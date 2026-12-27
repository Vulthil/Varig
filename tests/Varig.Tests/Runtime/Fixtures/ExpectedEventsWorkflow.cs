namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ExpectedEventsWorkflow(IReadOnlyList<ExpectedEvent> events) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        var received = await context.WaitForAnyEventAsync("any", events, TimeSpan.FromDays(1));
        return received?.ToString() ?? "timed out";
    }
}
