namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ClockWorkflow(SideEffects effects) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        effects.Record($"start {context.Now:O}");
        await context.StepAsync("work", _ => Task.CompletedTask);
        effects.Record($"after work {context.Now:O}");
        await context.SleepAsync("pause", TimeSpan.FromHours(1));
        effects.Record($"after pause {context.Now:O}");
        return "done";
    }
}
