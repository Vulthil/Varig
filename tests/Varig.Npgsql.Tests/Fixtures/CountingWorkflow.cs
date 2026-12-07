namespace Varig.Npgsql.Tests.Fixtures;

internal sealed class CountingWorkflow(StepCounter counter) : Workflow<string, int>
{
    public override async Task<int> RunAsync(string input, IWorkflowContext context)
    {
        await context.StepAsync(
            "first",
            step =>
            {
                counter.Record(step);
                return Task.CompletedTask;
            });
        await context.StepAsync(
            "second",
            step =>
            {
                counter.Record(step);
                return Task.CompletedTask;
            });
        return input.Length;
    }
}
