namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ParallelWorkflow : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await Task.WhenAll(
            context.StepAsync("first", async _ =>
            {
                await Task.Yield();
                return 1;
            }),
            context.StepAsync("second", async _ =>
            {
                await Task.Yield();
                return 2;
            }));

        return "done";
    }
}
