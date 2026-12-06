namespace Varig.Tests.Runtime.Fixtures;

internal sealed class CatchAllWorkflow : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        try
        {
            await context.SleepAsync("pause", TimeSpan.FromHours(1));
            return "slept";
        }
        catch (Exception)
        {
            return "swallowed";
        }
    }
}
