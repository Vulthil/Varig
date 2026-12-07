using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Varig.Analyzers;

/// <summary>
/// Reports workflow code that makes a new id outside a step (VARIG002), such as <c>Guid.NewGuid()</c> in
/// <c>RunAsync</c>.
/// </summary>
/// <remarks>
/// Varig runs a workflow's code again on every replay, so code outside a step must make the same decisions every time.
/// <c>Guid.NewGuid()</c> and <c>Guid.CreateVersion7()</c> return another id on a replay; <c>context.NewGuid(name)</c>
/// returns the same id for the same run and name. The analyzer checks the same code as VARIG001: it follows calls
/// between the workflow class's own members, and a helper that only a step calls is not checked.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NewGuidAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor Rule = new(
        id: "VARIG002",
        title: "Make new ids with context.NewGuid in workflow code",
        messageFormat: "'{0}' makes a new id outside a step, so a replay makes another id than the first execution. Use context.NewGuid(name), or make the id inside a step.",
        category: "Determinism",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Varig runs a workflow's code again on every replay, so code outside a step must make the same decisions every time. context.NewGuid(name) returns the same id for the same run and name on every replay.",
        helpLinkUri: "https://github.com/Vulthil/Varig/blob/main/docs/articles/analyzers.md#varig002");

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
            WorkflowCodeScan.Start(compilationContext, Rule, NewGuidApi.Find(compilationContext.Compilation)));
    }
}
