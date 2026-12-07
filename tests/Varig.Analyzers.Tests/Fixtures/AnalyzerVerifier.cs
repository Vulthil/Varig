using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Varig.Analyzers.Tests.Fixtures;

internal static class AnalyzerVerifier
{
    private const string GlobalUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Threading.Tasks;
        global using Varig;
        """;

    private static readonly MetadataReference[] References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)),
    ];

    public static async Task VerifyAsync<TAnalyzer>(string markup)
        where TAnalyzer : DiagnosticAnalyzer, new()
    {
        var (source, expectedSpans) = ParseMarkup(markup);
        var ruleIds = new TAnalyzer().SupportedDiagnostics.Select(rule => rule.Id).ToList();
        var diagnostics = await AnalyzeAsync<TAnalyzer>(source);
        diagnostics.Select(diagnostic => diagnostic.Id).ShouldAllBe(id => ruleIds.Contains(id));
        diagnostics.Select(diagnostic => diagnostic.Location.SourceSpan).ShouldBe(expectedSpans);
    }

    public static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync<TAnalyzer>(string source)
        where TAnalyzer : DiagnosticAnalyzer, new()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = CSharpCompilation.Create(
            "Workflows",
            [
                CSharpSyntaxTree.ParseText(GlobalUsings, parseOptions, cancellationToken: cancellationToken),
                CSharpSyntaxTree.ParseText(source, parseOptions, path: "Workflow.cs", cancellationToken: cancellationToken),
            ],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        compilation.GetDiagnostics(cancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ShouldBeEmpty();

        var diagnostics = await compilation
            .WithAnalyzers([new TAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(cancellationToken);
        return [.. diagnostics.OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start)];
    }

    private static (string Source, List<TextSpan> Spans) ParseMarkup(string markup)
    {
        var source = new StringBuilder();
        var spans = new List<TextSpan>();
        var spanStart = 0;
        var index = 0;
        while (index < markup.Length)
        {
            if (markup.AsSpan(index).StartsWith("[|"))
            {
                spanStart = source.Length;
                index += 2;
            }
            else if (markup.AsSpan(index).StartsWith("|]"))
            {
                spans.Add(TextSpan.FromBounds(spanStart, source.Length));
                index += 2;
            }
            else
            {
                source.Append(markup[index]);
                index++;
            }
        }

        return (source.ToString(), spans);
    }
}
