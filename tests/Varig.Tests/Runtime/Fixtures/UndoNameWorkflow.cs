namespace Varig.Tests.Runtime.Fixtures;

internal sealed class UndoNameWorkflow(SideEffects effects) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        var compensation = new Compensation(context);
        compensation.Add("unsend", RecordAsync);
        switch (input)
        {
            case "undo-after-step":
                await context.StepAsync("send", RecordAsync);
                compensation.Add("send", RecordAsync);
                break;
            case "step-after-undo":
                await context.StepAsync("unsend", RecordAsync);
                break;
            case "colon":
                compensation.Add("un:send", RecordAsync);
                break;
        }

        return "done";
    }

    private Task RecordAsync(StepContext step)
    {
        effects.Record(step.StepName);
        return Task.CompletedTask;
    }
}
