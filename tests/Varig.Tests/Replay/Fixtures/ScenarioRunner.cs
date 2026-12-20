using Microsoft.Extensions.DependencyInjection;
using Varig.Storage;
using Varig.Testing;

namespace Varig.Tests.Replay.Fixtures;

internal static class ScenarioRunner
{
    private const string WorkflowId = "onboarding-42";
    private const string ServiceId = "service-42";

    public static Task<ScenarioRun> RunAsync(OnboardingScenario scenario, CancellationToken cancellationToken) =>
        RunAsync(scenario, crashAtWrite: null, CrashPoint.BeforeSave, cancellationToken);

    public static async Task<ScenarioRun> RunAsync(
        OnboardingScenario scenario,
        int? crashAtWrite,
        CrashPoint crashPoint,
        CancellationToken cancellationToken)
    {
        var store = new CrashingStore(new InMemoryWorkflowStore(), crashAtWrite, crashPoint);
        await using var host = WorkflowTestHost.Create(
            varig => varig.AddWorkflow<OnboardingWorkflow>().AddMessage<WelcomeMessage>(),
            services => services
                .AddSingleton<StepLog>()
                .AddSingleton<IWorkflowStore>(store));

        await host.StartAsync<OnboardingWorkflow>(WorkflowId, InputFor(scenario), cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), cancellationToken);
        if (scenario == OnboardingScenario.Confirmed)
        {
            await host.PublishEventAsync(ServiceId, new ServiceConfirmed("active"), cancellationToken);
            await host.AdvanceTimeAsync(TimeSpan.FromDays(14), cancellationToken);
        }
        else if (scenario == OnboardingScenario.Canceled)
        {
            await host.CancelAsync(WorkflowId, "The customer left.", cancellationToken);
        }

        var journal = await store.GetJournalAsync(WorkflowId, cancellationToken);
        var run = await host.GetRunAsync(WorkflowId, cancellationToken);
        return new ScenarioRun(
            run with { Error = WithoutStackTrace(run.Error) },
            [.. journal.Select(entry => WithoutRandomEventId(entry) with { Error = WithoutStackTrace(entry.Error) })],
            new Dictionary<string, int>(host.Services.GetRequiredService<StepLog>().Runs, StringComparer.Ordinal),
            [.. host.SentMessages.Select(message => message.MessageId)],
            store.WriteCount,
            store.CrashedWrite);
    }

    private static OnboardingInput InputFor(OnboardingScenario scenario) => scenario switch
    {
        OnboardingScenario.Confirmed => new OnboardingInput("42", ChargeFailures: 1, Compensate: true),
        OnboardingScenario.Compensated => new OnboardingInput("42", ChargeFailures: 2, Compensate: true),
        OnboardingScenario.Failed => new OnboardingInput("42", ChargeFailures: 2, Compensate: false),
        OnboardingScenario.Canceled => new OnboardingInput("42", ChargeFailures: 0, Compensate: true),
        _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "The scenario has no input."),
    };

    private static JournalEntry WithoutRandomEventId(JournalEntry entry) =>
        entry.EventId is null ? entry : entry with { EventId = Guid.Empty };

    // A replay rethrows a failure from the journal at another place in the engine than the first execution threw it,
    // and no replay reads a stack trace, so the sweep compares only what the run decided.
    private static WorkflowError? WithoutStackTrace(WorkflowError? error) => error is null ? null : error with { StackTrace = null };
}
