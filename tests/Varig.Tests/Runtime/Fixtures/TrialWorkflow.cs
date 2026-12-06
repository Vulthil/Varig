namespace Varig.Tests.Runtime.Fixtures;

internal sealed class TrialWorkflow(SideEffects effects) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        await context.StepAsync("provision", _ =>
        {
            effects.Record("provision");
            return Task.CompletedTask;
        });

        await context.SleepAsync("trial-period", TimeSpan.FromDays(14));

        await context.StepAsync("trial-ending-email", _ =>
        {
            effects.Record("trial-ending-email");
            return Task.CompletedTask;
        });

        return "done";
    }
}
