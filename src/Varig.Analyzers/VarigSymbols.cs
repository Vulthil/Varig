using Microsoft.CodeAnalysis;

namespace Varig.Analyzers;

internal sealed class VarigSymbols
{
    private readonly INamedTypeSymbol _workflow;
    private readonly INamedTypeSymbol _workflowContext;
    private readonly INamedTypeSymbol? _workflowContextExtensions;
    private readonly INamedTypeSymbol _dateTime;
    private readonly INamedTypeSymbol _dateTimeOffset;
    private readonly INamedTypeSymbol? _timeProvider;

    private VarigSymbols(
        INamedTypeSymbol workflow,
        INamedTypeSymbol workflowContext,
        INamedTypeSymbol? workflowContextExtensions,
        INamedTypeSymbol dateTime,
        INamedTypeSymbol dateTimeOffset,
        INamedTypeSymbol? timeProvider)
    {
        _workflow = workflow;
        _workflowContext = workflowContext;
        _workflowContextExtensions = workflowContextExtensions;
        _dateTime = dateTime;
        _dateTimeOffset = dateTimeOffset;
        _timeProvider = timeProvider;
    }

    public static VarigSymbols? Find(Compilation compilation)
    {
        var workflow = compilation.GetTypeByMetadataName("Varig.Workflow`2");
        var workflowContext = compilation.GetTypeByMetadataName("Varig.IWorkflowContext");
        var dateTime = compilation.GetTypeByMetadataName("System.DateTime");
        var dateTimeOffset = compilation.GetTypeByMetadataName("System.DateTimeOffset");
        if (workflow is null || workflowContext is null || dateTime is null || dateTimeOffset is null)
        {
            return null;
        }

        return new VarigSymbols(
            workflow,
            workflowContext,
            compilation.GetTypeByMetadataName("Varig.WorkflowContextExtensions"),
            dateTime,
            dateTimeOffset,
            compilation.GetTypeByMetadataName("System.TimeProvider"));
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

    public bool IsClockProperty(IPropertySymbol property)
    {
        var type = property.ContainingType;
        if (SymbolEqualityComparer.Default.Equals(type, _dateTime))
        {
            return property.Name is "Now" or "UtcNow" or "Today";
        }

        return SymbolEqualityComparer.Default.Equals(type, _dateTimeOffset) && property.Name is "Now" or "UtcNow";
    }

    public bool IsClockMethod(IMethodSymbol method)
    {
        if (_timeProvider is null || method.Name is not ("GetUtcNow" or "GetLocalNow"))
        {
            return false;
        }

        for (var type = method.ContainingType; type is not null; type = type.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(type, _timeProvider))
            {
                return true;
            }
        }

        return false;
    }
}
