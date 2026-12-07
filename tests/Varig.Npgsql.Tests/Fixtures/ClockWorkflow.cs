namespace Varig.Npgsql.Tests.Fixtures;

internal sealed class ClockWorkflow(NowLog log) : Workflow<string, string>
{
    public override async Task<string> RunAsync(string input, IWorkflowContext context)
    {
        log.Record(context.Now);
        await context.StepAsync("work", _ => Task.CompletedTask);
        log.Record(context.Now);
        await context.SleepAsync("pause", TimeSpan.FromHours(1));
        log.Record(context.Now);
        return input;
    }
}
