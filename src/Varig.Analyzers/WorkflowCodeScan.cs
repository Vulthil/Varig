using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Varig.Analyzers;

// Collects, for one workflow class, every use of a step-only API and every call between the class's own members, then
// reports the uses that code outside a step can reach. A helper that only a step calls may use the API, like the step
// itself. Every rule shares this scan, so every rule checks the same code.
internal sealed class WorkflowCodeScan
{
    private readonly VarigSymbols _symbols;
    private readonly INamedTypeSymbol _workflowType;
    private readonly DiagnosticDescriptor _rule;
    private readonly IStepOnlyApi _api;
    private readonly object _gate = new();
    private readonly List<StepOnlyUse> _uses = [];
    private readonly Dictionary<ISymbol, HashSet<ISymbol>> _calls = new(SymbolEqualityComparer.Default);

    private WorkflowCodeScan(VarigSymbols symbols, INamedTypeSymbol workflowType, DiagnosticDescriptor rule, IStepOnlyApi api)
    {
        _symbols = symbols;
        _workflowType = workflowType;
        _rule = rule;
        _api = api;
    }

    public static void Start(CompilationStartAnalysisContext context, DiagnosticDescriptor rule, IStepOnlyApi? api)
    {
        if (api is null || VarigSymbols.Find(context.Compilation) is not { } symbols)
        {
            return;
        }

        context.RegisterSymbolStartAction(
            symbolContext => StartWorkflow(symbolContext, symbols, rule, api),
            SymbolKind.NamedType);
    }

    private static void StartWorkflow(
        SymbolStartAnalysisContext context,
        VarigSymbols symbols,
        DiagnosticDescriptor rule,
        IStepOnlyApi api)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class || !symbols.IsWorkflow(type))
        {
            return;
        }

        var scan = new WorkflowCodeScan(symbols, type, rule, api);
        context.RegisterOperationAction(scan.AnalyzePropertyReference, OperationKind.PropertyReference);
        context.RegisterOperationAction(scan.AnalyzeInvocation, OperationKind.Invocation);
        context.RegisterOperationAction(scan.AnalyzeObjectCreation, OperationKind.ObjectCreation);
        context.RegisterOperationAction(scan.AnalyzeMethodReference, OperationKind.MethodReference);
        context.RegisterSymbolEndAction(scan.ReportReachableUses);
    }

    private static bool IsRoot(ISymbol unit) => unit switch
    {
        IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } => true,
        IMethodSymbol { Name: "RunAsync", IsOverride: true } => true,
        IMethodSymbol => false,

        // A field or property initializer runs whenever an execution creates the workflow.
        _ => true,
    };

    private void AnalyzePropertyReference(OperationAnalysisContext context)
    {
        var reference = (IPropertyReferenceOperation)context.Operation;
        if (FindUnit(reference, context.ContainingSymbol) is not { } unit)
        {
            return;
        }

        var property = reference.Property;
        if (_api.FindUse(reference) is { } member)
        {
            AddUse(unit, reference, member);
        }
        else if (IsOwnMember(property))
        {
            AddCall(unit, property.OriginalDefinition.GetMethod);
            AddCall(unit, property.OriginalDefinition.SetMethod);
        }
    }

    private void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        if (FindUnit(invocation, context.ContainingSymbol) is not { } unit)
        {
            return;
        }

        var method = invocation.TargetMethod;
        if (_api.FindUse(invocation) is { } member)
        {
            AddUse(unit, invocation, member);
        }
        else if (IsOwnMember(method))
        {
            AddCall(unit, method.OriginalDefinition);
        }
    }

    private void AnalyzeObjectCreation(OperationAnalysisContext context)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (FindUnit(creation, context.ContainingSymbol) is { } unit && _api.FindUse(creation) is { } member)
        {
            AddUse(unit, creation, member);
        }
    }

    private void AnalyzeMethodReference(OperationAnalysisContext context)
    {
        var reference = (IMethodReferenceOperation)context.Operation;
        if (IsStepArgument(reference) || FindUnit(reference, context.ContainingSymbol) is not { } unit)
        {
            return;
        }

        // A method group passed anywhere but to a step may run outside a step, such as in a LINQ query.
        if (IsOwnMember(reference.Method))
        {
            AddCall(unit, reference.Method.OriginalDefinition);
        }
    }

    // Returns the member or local function that runs an operation, or null when the operation runs inside a step or
    // never runs, as in nameof.
    private ISymbol? FindUnit(IOperation operation, ISymbol containingSymbol)
    {
        for (var current = operation.Parent; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case INameOfOperation:
                    return null;
                case IAnonymousFunctionOperation function when IsStepArgument(function):
                    return null;
                case ILocalFunctionOperation localFunction:
                    return localFunction.Symbol;
            }
        }

        return containingSymbol;
    }

    private bool IsStepArgument(IOperation operation)
    {
        var parent = operation.Parent;
        while (parent is IDelegateCreationOperation or IConversionOperation)
        {
            parent = parent.Parent;
        }

        return parent is IArgumentOperation { Parent: IInvocationOperation invocation } && _symbols.RunsArgumentAsStep(invocation.TargetMethod);
    }

    private bool IsOwnMember(ISymbol member) =>
        member is IMethodSymbol { MethodKind: MethodKind.LocalFunction }
        || SymbolEqualityComparer.Default.Equals(member.ContainingType?.OriginalDefinition, _workflowType);

    private void AddUse(ISymbol unit, IOperation use, string member)
    {
        lock (_gate)
        {
            _uses.Add(new StepOnlyUse(unit, use.Syntax.GetLocation(), member));
        }
    }

    private void AddCall(ISymbol caller, ISymbol? callee)
    {
        if (callee is null)
        {
            return;
        }

        lock (_gate)
        {
            if (!_calls.TryGetValue(caller, out var callees))
            {
                callees = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
                _calls.Add(caller, callees);
            }

            callees.Add(callee);
        }
    }

    private void ReportReachableUses(SymbolAnalysisContext context)
    {
        lock (_gate)
        {
            var reachable = FindReachableUnits();
            foreach (var use in _uses.Where(use => reachable.Contains(use.Unit)))
            {
                context.ReportDiagnostic(Diagnostic.Create(_rule, use.Location, use.Member));
            }
        }
    }

    private HashSet<ISymbol> FindReachableUnits()
    {
        var units = _calls.Keys.Concat(_uses.Select(use => use.Unit));
        var reachable = new HashSet<ISymbol>(units.Where(IsRoot), SymbolEqualityComparer.Default);
        var pending = new Stack<ISymbol>(reachable);
        while (pending.Count > 0)
        {
            if (!_calls.TryGetValue(pending.Pop(), out var callees))
            {
                continue;
            }

            foreach (var callee in callees.Where(reachable.Add))
            {
                pending.Push(callee);
            }
        }

        return reachable;
    }
}
