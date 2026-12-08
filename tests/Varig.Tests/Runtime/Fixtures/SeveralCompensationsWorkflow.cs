namespace Varig.Tests.Runtime.Fixtures;

internal sealed class SeveralCompensationsWorkflow(SideEffects effects) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        var first = new Compensation(context);
        var second = new Compensation(context);
        first.Add("release-a", RecordAsync);
        second.Add("release-b", RecordAsync);
        first.Add("release-c", RecordAsync);
        var third = new Compensation(context);
        third.Add("release-d", RecordAsync);
        third.Clear();

        try
        {
            await context.StepAsync("fail", _ => throw new InvalidOperationException("The step failed."));
        }
        catch (StepFailedException)
        {
            await second.CompensateAsync();
            throw;
        }

        return "done";
    }

    private Task RecordAsync(StepContext step)
    {
        effects.Record(step.StepName);
        return Task.CompletedTask;
    }
}
