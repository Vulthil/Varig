using Microsoft.CodeAnalysis;

namespace Varig.Analyzers;

internal sealed class VarigSymbols
{
    private readonly INamedTypeSymbol _workflow;
    private readonly INamedTypeSymbol _workflowContext;
    private readonly INamedTypeSymbol? _workflowContextExtensions;
    private readonly INamedTypeSymbol? _compensation;

    private VarigSymbols(
        INamedTypeSymbol workflow,
        INamedTypeSymbol workflowContext,
        INamedTypeSymbol? workflowContextExtensions,
        INamedTypeSymbol? compensation)
    {
        _workflow = workflow;
        _workflowContext = workflowContext;
        _workflowContextExtensions = workflowContextExtensions;
        _compensation = compensation;
    }

    public static VarigSymbols? Find(Compilation compilation)
    {
        var workflow = compilation.GetTypeByMetadataName("Varig.Workflow`2");
        var workflowContext = compilation.GetTypeByMetadataName("Varig.IWorkflowContext");
        if (workflow is null || workflowContext is null)
        {
            return null;
        }

        return new VarigSymbols(
            workflow,
            workflowContext,
            compilation.GetTypeByMetadataName("Varig.WorkflowContextExtensions"),
            compilation.GetTypeByMetadataName("Varig.Compensation"));
    }

    public bool IsWorkflow(INamedTypeSymbol type)
    {
        for (var baseType = type.BaseType; baseType is not null; baseType = baseType.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(baseType.OriginalDefinition, _workflow))
            {
                return true;
            }
        }

        return false;
    }

    // A step's work and an undo action's work both run as a step, so code that only they reach is step code.
    public bool RunsArgumentAsStep(IMethodSymbol method)
    {
        var type = method.ContainingType.OriginalDefinition;
        return method.Name switch
        {
            "StepAsync" => SymbolEqualityComparer.Default.Equals(type, _workflowContext)
                || SymbolEqualityComparer.Default.Equals(type, _workflowContextExtensions),
            "Add" => SymbolEqualityComparer.Default.Equals(type, _compensation),
            _ => false,
        };
    }
}
