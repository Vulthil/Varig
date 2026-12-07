using Varig.Analyzers.Tests.Fixtures;

namespace Varig.Analyzers.Tests;

public sealed class RandomnessAnalyzerTests
{
    [Theory]
    [InlineData("[|Random.Shared|].Next()")]
    [InlineData("[|new Random()|].Next()")]
    [InlineData("[|RandomNumberGenerator.GetInt32(10)|]")]
    [InlineData("[|RandomNumberGenerator.GetHexString(8)|]")]
    [InlineData("[|RandomNumberGenerator.Create()|]")]
    public async Task ARandomNumberThatRunAsyncMakesIsReported(string expression)
    {
        // Arrange
        var markup = $$"""
            using System.Security.Cryptography;

            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var value = {{expression}};
                    return Task.FromResult($"{value}");
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<RandomnessAnalyzer>(markup);
    }

    [Fact]
    public async Task ARandomNumberGeneratorThatTheWorkflowGetsIsReported()
    {
        // Arrange
        const string Markup = """
            using System.Security.Cryptography;

            sealed class Onboarding(RandomNumberGenerator generator) : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var buffer = new byte[4];
                    [|generator.GetBytes(buffer)|];
                    return Task.FromResult(Convert.ToHexString(buffer));
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<RandomnessAnalyzer>(Markup);
    }

    [Theory]
    [InlineData("Random.Shared.Next()", "'Random.Shared'")]
    [InlineData("new Random().Next()", "'new Random()'")]
    [InlineData("System.Security.Cryptography.RandomNumberGenerator.GetInt32(10)", "'RandomNumberGenerator.GetInt32()'")]
    public async Task TheDiagnosticNamesTheMemberThatMakesTheNumber(string expression, string member)
    {
        // Arrange
        var source = $$"""
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult({{expression}}.ToString());
            }
            """;

        // Act
        var diagnostics = await AnalyzerVerifier.AnalyzeAsync<RandomnessAnalyzer>(source);

        // Assert
        diagnostics.ShouldHaveSingleItem().GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            .ShouldStartWith($"{member} makes a random number outside a step");
    }

    [Fact]
    public async Task ARandomNumberThatCreatesTheWorkflowIsReported()
    {
        // Arrange
        const string Markup = """
            using System.Security.Cryptography;

            sealed class Onboarding : Workflow<string, string>
            {
                private readonly Random _random = [|new Random()|];
                private readonly int _salt;

                public Onboarding() => _salt = [|Random.Shared|].Next();

                public int Variant { get; } = [|RandomNumberGenerator.GetInt32(2)|];

                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult($"{_random} {_salt} {Variant}");
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<RandomnessAnalyzer>(Markup);
    }

    [Fact]
    public async Task AHelperThatRunAsyncCallsIsReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult(PickVariant() == 0 ? "a" : "b");

                private static int PickVariant() => [|Random.Shared|].Next(2);
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<RandomnessAnalyzer>(Markup);
    }

    [Fact]
    public async Task ARandomNumberInsideAStepIsNotReported()
    {
        // Arrange
        const string Markup = """
            using System.Security.Cryptography;

            sealed class Onboarding : Workflow<string, string>
            {
                public override async Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var first = await context.StepAsync("first", _ => Task.FromResult(Random.Shared.Next(2)));
                    var second = await context.StepAsync("second", async _ =>
                    {
                        await Task.Yield();
                        return new Random().Next() + RandomNumberGenerator.GetInt32(10);
                    });
                    return $"{first} {second}";
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<RandomnessAnalyzer>(Markup);
    }

    [Fact]
    public async Task AHelperThatOnlyAStepCallsIsNotReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    context.StepAsync("pick-variant", _ => Task.FromResult(PickVariant() == 0 ? "a" : "b"));

                private static int PickVariant() => Random.Shared.Next(2);
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<RandomnessAnalyzer>(Markup);
    }

    [Fact]
    public async Task ARandomWithASeedAndCodeOutsideAWorkflowAreNotReported()
    {
        // Arrange
        const string Markup = """
            sealed class Onboarding : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var fixedSeed = new Random(42).Next();
                    var seedFromTheRun = new Random(context.NewGuid("seed").GetHashCode()).Next();
                    return Task.FromResult($"{fixedSeed} {seedFromTheRun}");
                }
            }

            sealed class Dice
            {
                private readonly Random _random = new();

                public int Roll() => Random.Shared.Next(1, 7) + _random.Next(6);
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<RandomnessAnalyzer>(Markup);
    }
}
