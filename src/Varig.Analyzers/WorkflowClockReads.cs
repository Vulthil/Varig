using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Varig.Analyzers;

// Collects, for one workflow class, every clock read and every call between the class's own members, then reports the
// reads that code outside a step can reach. A helper that only a step calls may read the clock, like the step itself.
internal sealed class WorkflowClockReads
{
    private readonly VarigSymbols _symbols;
    private readonly INamedTypeSymbol _workflowType;
    private readonly object _gate = new();
    private readonly List<ClockRead> _reads = [];
    private readonly Dictionary<ISymbol, HashSet<ISymbol>> _calls = new(SymbolEqualityComparer.Default);

    private WorkflowClockReads(VarigSymbols symbols, INamedTypeSymbol workflowType)
    {
        _symbols = symbols;
        _workflowType = workflowType;
    }

    public static void Start(SymbolStartAnalysisContext context, VarigSymbols symbols)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class || !symbols.IsWorkflow(type))
        {
            return;
        }

        var reads = new WorkflowClockReads(symbols, type);
        context.RegisterOperationAction(reads.AnalyzePropertyReference, OperationKind.PropertyReference);
        context.RegisterOperationAction(reads.AnalyzeInvocation, OperationKind.Invocation);
        context.RegisterOperationAction(reads.AnalyzeMethodReference, OperationKind.MethodReference);
        context.RegisterSymbolEndAction(reads.ReportReachableReads);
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
        if (_symbols.IsClockProperty(property))
        {
            AddRead(unit, reference, $"{property.ContainingType.Name}.{property.Name}");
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
        if (_symbols.IsClockMethod(method))
        {
            AddRead(unit, invocation, $"{method.ContainingType.Name}.{method.Name}()");
        }
        else if (IsOwnMember(method))
        {
            AddCall(unit, method.OriginalDefinition);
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

        return parent is IArgumentOperation { Parent: IInvocationOperation invocation } && _symbols.IsStep(invocation.TargetMethod);
    }

    private bool IsOwnMember(ISymbol member) =>
        member is IMethodSymbol { MethodKind: MethodKind.LocalFunction }
        || SymbolEqualityComparer.Default.Equals(member.ContainingType?.OriginalDefinition, _workflowType);

    private void AddRead(ISymbol unit, IOperation read, string member)
    {
        lock (_gate)
        {
            _reads.Add(new ClockRead(unit, read.Syntax.GetLocation(), member));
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

    private void ReportReachableReads(SymbolAnalysisContext context)
    {
        lock (_gate)
        {
            var reachable = FindReachableUnits();
            foreach (var read in _reads.Where(read => reachable.Contains(read.Unit)))
            {
                context.ReportDiagnostic(Diagnostic.Create(ClockReadAnalyzer.Rule, read.Location, read.Member));
            }
        }
    }

    private HashSet<ISymbol> FindReachableUnits()
    {
        var units = _calls.Keys.Concat(_reads.Select(read => read.Unit));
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
