using Microsoft.CodeAnalysis;

namespace Varig.Analyzers;

internal sealed class VarigSymbols
{
    private readonly INamedTypeSymbol _workflow;
    private readonly INamedTypeSymbol _workflowContext;
    private readonly INamedTypeSymbol? _workflowContextExtensions;

    private VarigSymbols(
        INamedTypeSymbol workflow,
        INamedTypeSymbol workflowContext,
        INamedTypeSymbol? workflowContextExtensions)
    {
        _workflow = workflow;
        _workflowContext = workflowContext;
        _workflowContextExtensions = workflowContextExtensions;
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
            compilation.GetTypeByMetadataName("Varig.WorkflowContextExtensions"));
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

    public bool IsStep(IMethodSymbol method)
    {
        if (method.Name != "StepAsync")
        {
            return false;
        }

        var type = method.ContainingType.OriginalDefinition;
        return SymbolEqualityComparer.Default.Equals(type, _workflowContext)
            || SymbolEqualityComparer.Default.Equals(type, _workflowContextExtensions);
    }
}
