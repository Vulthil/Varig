using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Varig.Analyzers;

// The clock reads that VARIG001 reports: DateTime.Now, UtcNow and Today, DateTimeOffset.Now and UtcNow, and
// TimeProvider.GetUtcNow() and GetLocalNow().
internal sealed class ClockApi : IStepOnlyApi
{
    private readonly INamedTypeSymbol _dateTime;
    private readonly INamedTypeSymbol _dateTimeOffset;
    private readonly INamedTypeSymbol? _timeProvider;

    private ClockApi(INamedTypeSymbol dateTime, INamedTypeSymbol dateTimeOffset, INamedTypeSymbol? timeProvider)
    {
        _dateTime = dateTime;
        _dateTimeOffset = dateTimeOffset;
        _timeProvider = timeProvider;
    }

    public static ClockApi? Find(Compilation compilation)
    {
        var dateTime = compilation.GetTypeByMetadataName("System.DateTime");
        var dateTimeOffset = compilation.GetTypeByMetadataName("System.DateTimeOffset");
        if (dateTime is null || dateTimeOffset is null)
        {
            return null;
        }

        return new ClockApi(dateTime, dateTimeOffset, compilation.GetTypeByMetadataName("System.TimeProvider"));
    }

    public string? FindUse(IOperation operation) => operation switch
    {
        IPropertyReferenceOperation { Property: var property } when IsClockProperty(property) => MemberNames.Of(property),
        IInvocationOperation { TargetMethod: var method } when IsClockMethod(method) => MemberNames.Of(method),
        _ => null,
    };

    private bool IsClockProperty(IPropertySymbol property)
    {
        var type = property.ContainingType;
        if (SymbolEqualityComparer.Default.Equals(type, _dateTime))
        {
            return property.Name is "Now" or "UtcNow" or "Today";
        }

        return SymbolEqualityComparer.Default.Equals(type, _dateTimeOffset) && property.Name is "Now" or "UtcNow";
    }

    private bool IsClockMethod(IMethodSymbol method)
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
