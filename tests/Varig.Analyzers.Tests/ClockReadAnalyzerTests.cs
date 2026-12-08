using Varig.Analyzers.Tests.Fixtures;

namespace Varig.Analyzers.Tests;

public sealed class ClockReadAnalyzerTests
{
    [Theory]
    [InlineData("DateTime.Now")]
    [InlineData("DateTime.UtcNow")]
    [InlineData("DateTime.Today")]
    [InlineData("DateTimeOffset.Now")]
    [InlineData("DateTimeOffset.UtcNow")]
    public async Task AClockPropertyThatRunAsyncReadsIsReported(string member)
    {
        // Arrange
        var markup = $$"""
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var now = [|{{member}}|];
                    return Task.FromResult(now.ToString());
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(markup);
    }

    [Theory]
    [InlineData("GetUtcNow")]
    [InlineData("GetLocalNow")]
    public async Task ATimeProviderThatRunAsyncReadsIsReported(string method)
    {
        // Arrange
        var markup = $$"""
            sealed class Onboarding(TimeProvider clock) : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var now = [|clock.{{method}}()|];
                    return Task.FromResult(now.ToString());
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(markup);
    }

    [Fact]
    public async Task TheDiagnosticNamesTheMemberThatReadsTheClock()
    {
        // Arrange
        const string Source = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult(DateTime.UtcNow.ToString());
            }
            """;

        // Act
        var diagnostics = await AnalyzerVerifier.AnalyzeAsync<ClockReadAnalyzer>(Source);

        // Assert
        diagnostics.ShouldHaveSingleItem().GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            .ShouldStartWith("'DateTime.UtcNow' reads the clock outside a step");
    }

    [Fact]
    public async Task AClockReadInsideAStepIsNotReported()
    {
        // Arrange
        const string Markup = """
            enum OnboardingStep { Stamp }

            sealed class Onboarding : Workflow<string, string>
            {
                public override async Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var first = await context.StepAsync("first", _ => Task.FromResult(DateTime.UtcNow));
                    var second = await context.StepAsync(OnboardingStep.Stamp, async _ =>
                    {
                        await Task.Yield();
                        Func<DateTimeOffset> read = () => DateTimeOffset.Now;
                        return read();
                    });
                    await context.StepAsync(
                        "third",
                        _ =>
                        {
                            Console.WriteLine(DateTime.Now);
                            return Task.CompletedTask;
                        },
                        RetryPolicy.None);
                    return $"{first} {second}";
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task AClockReadInsideAnUndoActionIsNotReported()
    {
        // Arrange
        const string Markup = """
            enum TripStep { CancelHotel }

            sealed class Trip : Workflow<string, string>
            {
                public override async Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var compensation = new Compensation(context);
                    compensation.Add("cancel-flight", _ =>
                    {
                        Console.WriteLine(DateTime.UtcNow);
                        return Task.CompletedTask;
                    });
                    compensation.Add(TripStep.CancelHotel, _ => Task.FromResult(DateTime.Now), RetryPolicy.None);
                    compensation.Add("cancel-car", CancelCarAsync);
                    compensation.Add("cancel-train", _ => CancelTrainAsync());
                    await compensation.CompensateAsync();
                    return input;
                }

                private static Task CancelCarAsync(StepContext step) => Task.FromResult(DateTimeOffset.UtcNow);

                private static Task CancelTrainAsync() => Task.FromResult(DateTime.Today);
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task AClockReadThatNamesAnUndoActionIsReported()
    {
        // Arrange
        const string Markup = """
            sealed class Trip : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    new Compensation(context).Add($"cancel-{[|DateTime.UtcNow|]:yyyy}", _ => Task.CompletedTask);
                    return Task.FromResult(input);
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task ALambdaThatRunsOutsideAStepIsReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    Func<DateTime> read = () => [|DateTime.UtcNow|];
                    return Task.FromResult(read().ToString());
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task AHelperThatRunAsyncCallsIsReportedThroughEveryCall()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult(IsLate() ? "late" : "early");

                private static bool IsLate() => Hour() > 17;

                private static int Hour() => [|DateTime.UtcNow|].Hour;
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task AHelperThatOnlyAStepCallsIsNotReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    context.StepAsync("stamp", _ => Task.FromResult(Stamp()));

                private static string Stamp() => DateTime.UtcNow.ToString("O");
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task AMethodPassedAsAStepIsNotReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override async Task<string> RunAsync(string input, IWorkflowContext context) =>
                    (await context.StepAsync("stamp", StampAsync)).ToString();

                private static Task<DateTime> StampAsync(StepContext step) => Task.FromResult(DateTime.UtcNow);
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task AMethodPassedOutsideAStepIsReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult(string.Join(",", input.Select(Read)));

                private static DateTime Read(char character) => [|DateTime.UtcNow|];
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task ALocalFunctionIsReportedOnlyWhenCodeOutsideAStepCallsIt()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override async Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var started = Started();
                    var stamped = await context.StepAsync("stamp", _ => Task.FromResult(Stamped()));
                    return $"{started} {stamped}";

                    static DateTime Started() => [|DateTime.UtcNow|];

                    static DateTime Stamped() => DateTime.UtcNow;
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task APropertyIsReportedOnlyWhenCodeOutsideAStepReadsIt()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                private static DateTime Today => [|DateTime.Today|];

                private static DateTime Stamp => DateTime.UtcNow;

                public override async Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var stamp = await context.StepAsync("stamp", _ => Task.FromResult(Stamp));
                    return $"{Today} {stamp}";
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task AClockReadThatCreatesTheWorkflowIsReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                private readonly DateTime _created = [|DateTime.UtcNow|];
                private readonly DateTimeOffset _constructed;

                public Onboarding() => _constructed = [|DateTimeOffset.UtcNow|];

                public DateTime Started { get; } = [|DateTime.Now|];

                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult($"{_created} {_constructed} {Started}");
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task AWorkflowThatDerivesFromAnotherClassOrIsGenericIsChecked()
    {
        // Arrange
        const string Markup = """
            abstract class AuditedWorkflow<TInput> : Workflow<TInput, string>;

            sealed class Onboarding : AuditedWorkflow<string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult([|DateTime.UtcNow|].ToString());
            }

            sealed class Echo<T> : Workflow<T, string>
            {
                public override Task<string> RunAsync(T input, IWorkflowContext context) =>
                    Task.FromResult([|DateTimeOffset.UtcNow|].ToString());
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }

    [Fact]
    public async Task ContextNowNameofAndCodeOutsideAWorkflowAreNotReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult($"{context.Now} {nameof(DateTime.UtcNow)}");
            }

            sealed class Clock
            {
                public DateTime Read() => DateTime.UtcNow;
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<ClockReadAnalyzer>(Markup);
    }
}
