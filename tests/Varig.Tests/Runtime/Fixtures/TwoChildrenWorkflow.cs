namespace Varig.Tests.Runtime.Fixtures;

internal sealed class TwoChildrenWorkflow : Workflow<TwoChildrenInput, string>
{
    public override async Task<string> RunAsync(TwoChildrenInput input, IWorkflowContext context)
    {
        var first = await context.StartChildAsync<ProvisionChildWorkflow, string>(
            "first",
            new ChildRequest("first", WaitsForConfirmation: input.ChildrenWaitForConfirmation));
        var second = await context.StartChildAsync<ProvisionChildWorkflow, string>(
            "second",
            new ChildRequest("second", WaitsForConfirmation: input.ChildrenWaitForConfirmation));
        if (input.DelayBeforeWait > TimeSpan.Zero)
        {
            await context.SleepAsync("delay", input.DelayBeforeWait);
        }

        var firstResult = await first.GetResultAsync();
        var secondResult = await second.GetResultAsync();
        return $"{firstResult} + {secondResult}";
    }
}
