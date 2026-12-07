namespace Varig.Npgsql.Tests.Fixtures;

internal sealed class ReportingWorkflow(StartedRuns startedRuns) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await context.StepAsync(
            "report",
            step =>
            {
                startedRuns.Record(step);
                return Task.CompletedTask;
            });
        return input;
    }
}
