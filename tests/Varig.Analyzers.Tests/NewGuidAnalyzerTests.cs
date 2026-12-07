using Varig.Analyzers.Tests.Fixtures;

namespace Varig.Analyzers.Tests;

public sealed class NewGuidAnalyzerTests
{
    [Theory]
    [InlineData("Guid.NewGuid()")]
    [InlineData("Guid.CreateVersion7()")]
    [InlineData("Guid.CreateVersion7(context.Now)")]
    public async Task ANewGuidThatRunAsyncMakesIsReported(string call)
    {
        // Arrange
        var markup = $$"""
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var id = [|{{call}}|];
                    return Task.FromResult(id.ToString());
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<NewGuidAnalyzer>(markup);
    }

    [Fact]
    public async Task TheDiagnosticNamesTheMethodAndPointsToContextNewGuid()
    {
        // Arrange
        const string Source = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult(Guid.NewGuid().ToString());
            }
            """;

        // Act
        var diagnostics = await AnalyzerVerifier.AnalyzeAsync<NewGuidAnalyzer>(Source);

        // Assert
        var message = diagnostics.ShouldHaveSingleItem().GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        message.ShouldStartWith("'Guid.NewGuid()' makes a new id outside a step");
        message.ShouldContain("context.NewGuid(name)");
    }

    [Fact]
    public async Task ANewGuidThatCreatesTheWorkflowIsReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                private readonly Guid _created = [|Guid.NewGuid()|];
                private readonly Guid _constructed;

                public Onboarding() => _constructed = [|Guid.CreateVersion7()|];

                public Guid Id { get; } = [|Guid.NewGuid()|];

                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult($"{_created} {_constructed} {Id}");
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<NewGuidAnalyzer>(Markup);
    }

    [Fact]
    public async Task AHelperThatRunAsyncCallsIsReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult(NewOrderNumber());

                private static string NewOrderNumber() => [|Guid.NewGuid()|].ToString("N");
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<NewGuidAnalyzer>(Markup);
    }

    [Fact]
    public async Task ANewGuidInsideAStepIsNotReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override async Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var first = await context.StepAsync("first", _ => Task.FromResult(Guid.NewGuid()));
                    var second = await context.StepAsync("second", async _ =>
                    {
                        await Task.Yield();
                        return Guid.CreateVersion7();
                    });
                    return $"{first} {second}";
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<NewGuidAnalyzer>(Markup);
    }

    [Fact]
    public async Task AHelperThatOnlyAStepCallsIsNotReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    context.StepAsync("order-number", _ => Task.FromResult(NewOrderNumber()));

                private static string NewOrderNumber() => Guid.NewGuid().ToString("N");
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<NewGuidAnalyzer>(Markup);
    }

    [Fact]
    public async Task ContextNewGuidOtherGuidMembersAndCodeOutsideAWorkflowAreNotReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult($"{context.NewGuid("order")} {Guid.Parse(input)} {Guid.Empty}");
            }

            sealed class Ids
            {
                private readonly Guid _first = Guid.NewGuid();

                public Guid Next() => _first == Guid.Empty ? Guid.Empty : Guid.NewGuid();
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<NewGuidAnalyzer>(Markup);
    }
}
