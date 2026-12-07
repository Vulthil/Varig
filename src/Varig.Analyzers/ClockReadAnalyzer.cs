using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Varig.Analyzers;

/// <summary>
/// Reports workflow code that reads the clock outside a step (VARIG001), such as <c>DateTime.UtcNow</c> in
/// <c>RunAsync</c>.
/// </summary>
/// <remarks>
/// Varig runs a workflow's code again on every replay, so code outside a step must make the same decisions every time.
/// A clock read returns another time on a replay; <c>context.Now</c> returns the same time. The analyzer follows calls
/// between the workflow class's own members: a helper method that code outside a step calls is checked too, and one
/// that only a step calls is not.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ClockReadAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor Rule = new(
        id: "VARIG001",
        title: "Read the time from context.Now in workflow code",
        messageFormat: "'{0}' reads the clock outside a step, so a replay reads another time than the first execution. Use context.Now, or read the time inside a step.",
        category: "Determinism",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Varig runs a workflow's code again on every replay, so code outside a step must make the same decisions every time. context.Now returns the same time on every replay.",
        helpLinkUri: "https://github.com/Vulthil/Varig/blob/main/docs/articles/analyzers.md#varig001");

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
        {
            if (VarigSymbols.Find(compilationContext.Compilation) is { } symbols)
            {
                compilationContext.RegisterSymbolStartAction(
                    symbolContext => WorkflowClockReads.Start(symbolContext, symbols),
                    SymbolKind.NamedType);
            }
        });
    }
}
