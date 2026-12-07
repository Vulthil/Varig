using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Varig.Analyzers;

/// <summary>
/// Reports workflow code that makes a random number outside a step (VARIG003), such as <c>Random.Shared.Next()</c> in
/// <c>RunAsync</c>.
/// </summary>
/// <remarks>
/// Varig runs a workflow's code again on every replay, so code outside a step must make the same decisions every time.
/// <c>Random.Shared</c>, <c>new Random()</c> and <c>RandomNumberGenerator</c> give another number on a replay. A step
/// saves its result in the journal, so a number made in a step is the same on every replay. A <c>Random</c> with a seed
/// gives the same numbers for the same seed, so the analyzer does not report it. The analyzer checks the same code as
/// VARIG001: it follows calls between the workflow class's own members, and a helper that only a step calls is not
/// checked.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RandomnessAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor Rule = new(
        id: "VARIG003",
        title: "Make random numbers inside a step",
        messageFormat: "'{0}' makes a random number outside a step, so a replay gets another number than the first execution. Make the number inside a step.",
        category: "Determinism",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Varig runs a workflow's code again on every replay, so code outside a step must make the same decisions every time. A step saves its result in the journal, so every replay gets the same number.",
        helpLinkUri: "https://github.com/Vulthil/Varig/blob/main/docs/articles/analyzers.md#varig003");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static compilationContext =>
            WorkflowCodeScan.Start(compilationContext, Rule, RandomnessApi.Find(compilationContext.Compilation)));
    }
}
