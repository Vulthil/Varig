using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Replay.Fixtures;

namespace Varig.Tests.Replay;

public sealed class CrashSweepTests
{
    private static readonly (OnboardingScenario Scenario, int Writes, WorkflowStatus Status)[] UncrashedRuns =
    [
        (OnboardingScenario.Confirmed, 13, WorkflowStatus.Completed),
        (OnboardingScenario.Compensated, 7, WorkflowStatus.Completed),
        (OnboardingScenario.Failed, 7, WorkflowStatus.Failed),
        (OnboardingScenario.Canceled, 7, WorkflowStatus.Canceled),
    ];

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public static TheoryData<OnboardingScenario, int, WorkflowStatus> Scenarios => new(UncrashedRuns);

    public static TheoryData<OnboardingScenario, int, CrashPoint> Crashes => new(
        from uncrashed in UncrashedRuns
        from write in Enumerable.Range(1, uncrashed.Writes)
        from point in Enum.GetValues<CrashPoint>()
        select (uncrashed.Scenario, write, point));

    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task AnUncrashedRunFinishesAfterEveryWriteTheSweepCrashes(
        OnboardingScenario scenario,
        int writes,
        WorkflowStatus status)
    {
        // Act
        var uncrashed = await ScenarioRunner.RunAsync(scenario, _cancellationToken);

        // Assert
        uncrashed.Run.Status.ShouldBe(status);
        uncrashed.WriteCount.ShouldBe(writes);
        uncrashed.SentMessageIds.ShouldBe(["onboarding-42:welcome"]);
    }

    [Theory]
    [MemberData(nameof(Crashes))]
    public async Task ARunEndsLikeTheUncrashedRunAfterACrashAtAnyWrite(OnboardingScenario scenario, int write, CrashPoint point)
    {
        // Arrange
        var uncrashed = await ScenarioRunner.RunAsync(scenario, _cancellationToken);

        // Act
        var crashed = await ScenarioRunner.RunAsync(scenario, write, point, _cancellationToken);

        // Assert
        var crashedWrite = crashed.CrashedWrite.ShouldNotBeNull();
        crashed.Run.ShouldBe(uncrashed.Run, $"The run differs after a crash {point} '{crashedWrite.Description}'.");
        crashed.Journal.ShouldBe(
            uncrashed.Journal,
            ignoreOrder: true,
            $"The journal differs after a crash {point} '{crashedWrite.Description}'.");
    }

    [Theory]
    [MemberData(nameof(Crashes))]
    public async Task OnlyAStepWhoseResultWasNotSavedRunsAgainAfterACrash(OnboardingScenario scenario, int write, CrashPoint point)
    {
        // Arrange
        var uncrashed = await ScenarioRunner.RunAsync(scenario, _cancellationToken);

        // Act
        var crashed = await ScenarioRunner.RunAsync(scenario, write, point, _cancellationToken);

        // Assert
        var crashedWrite = crashed.CrashedWrite.ShouldNotBeNull();
        crashed.StepRuns.ShouldBe(
            WithRerunOfUnsavedStep(uncrashed.StepRuns, crashedWrite, point),
            ignoreOrder: true,
            $"The steps ran another number of times after a crash {point} '{crashedWrite.Description}'.");
    }

    [Theory]
    [MemberData(nameof(Crashes))]
    public async Task AMessageIsSentOnceAfterACrashAtAnyWrite(OnboardingScenario scenario, int write, CrashPoint point)
    {
        // Arrange
        var uncrashed = await ScenarioRunner.RunAsync(scenario, _cancellationToken);

        // Act
        var crashed = await ScenarioRunner.RunAsync(scenario, write, point, _cancellationToken);

        // Assert
        var crashedWrite = crashed.CrashedWrite.ShouldNotBeNull();
        crashed.SentMessageIds.ShouldBe(
            uncrashed.SentMessageIds,
            $"The run sent other messages after a crash {point} '{crashedWrite.Description}'.");
    }

    private static Dictionary<string, int> WithRerunOfUnsavedStep(
        IReadOnlyDictionary<string, int> stepRuns,
        StoreWrite crashedWrite,
        CrashPoint point)
    {
        var expected = new Dictionary<string, int>(stepRuns, StringComparer.Ordinal);
        if (point == CrashPoint.BeforeSave && crashedWrite.Entry is { Kind: JournalEntryKind.Step } entry)
        {
            expected[entry.Name]++;
        }

        return expected;
    }
}
