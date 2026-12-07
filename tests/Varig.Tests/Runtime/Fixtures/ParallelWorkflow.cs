namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ParallelWorkflow : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        // The first step waits until the second operation has started, so it cannot finish first and let the two
        // operations run one after the other.
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = context.StepAsync("first", async _ =>
        {
            await secondStarted.Task;
            return 1;
        });
        var second = context.StepAsync("second", _ => Task.FromResult(2));
        secondStarted.SetResult();

        await Task.WhenAll(first, second);
        return "done";
    }
}
