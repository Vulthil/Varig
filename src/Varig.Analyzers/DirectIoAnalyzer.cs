using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Varig.Analyzers;

/// <summary>
/// Reports workflow code that does I/O outside a step (VARIG004), such as an <c>HttpClient</c> call or a
/// <c>DbContext</c> query in <c>RunAsync</c>.
/// </summary>
/// <remarks>
/// Varig runs a workflow's code again on every replay. I/O outside a step runs again on every replay and can get
/// another result each time. A step runs its work at least once and saves the result in the journal, so a replay reads
/// the result instead. The analyzer knows a fixed list of I/O types: <c>HttpClient</c>, <c>File</c>,
/// <c>Directory</c>, <c>FileSystemInfo</c>, <c>FileStream</c>, <c>DbContext</c>, <c>IDbConnection</c>,
/// <c>IDbCommand</c>, <c>DbDataSource</c>, <c>Socket</c>, <c>TcpClient</c>, <c>UdpClient</c> and <c>Process</c>, and
/// the types that derive from them. It checks the same code as VARIG001: it follows calls between the workflow class's
/// own members, and a helper that only a step calls is not checked.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DirectIoAnalyzer : DiagnosticAnalyzer
{
    internal static readonly DiagnosticDescriptor Rule = new(
        id: "VARIG004",
        title: "Do I/O inside a step",
        messageFormat: "'{0}' does I/O outside a step, so every replay does it again and can get another result. Do it inside a step.",
        category: "Determinism",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Varig runs a workflow's code again on every replay. A step runs its work at least once and saves the result in the journal, so a replay reads the result instead of doing the work again.",
        helpLinkUri: "https://github.com/Vulthil/Varig/blob/main/docs/articles/analyzers.md#varig004");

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
            WorkflowCodeScan.Start(compilationContext, Rule, DirectIoApi.Find(compilationContext.Compilation)));
    }
}
