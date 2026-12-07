using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Varig.Analyzers;

// The new ids that VARIG002 reports: Guid.NewGuid() and every Guid.CreateVersion7 overload. A version 7 GUID has
// random bits after its timestamp, so it is new on every call even with a fixed time.
internal sealed class NewGuidApi : IStepOnlyApi
{
    private readonly INamedTypeSymbol _guid;

    private NewGuidApi(INamedTypeSymbol guid) => _guid = guid;

    public static NewGuidApi? Find(Compilation compilation) =>
        compilation.GetTypeByMetadataName("System.Guid") is { } guid ? new NewGuidApi(guid) : null;

    public string? FindUse(IOperation operation) =>
        operation is IInvocationOperation { TargetMethod: { Name: "NewGuid" or "CreateVersion7" } method }
        && SymbolEqualityComparer.Default.Equals(method.ContainingType, _guid)
            ? MemberNames.Of(method)
            : null;
}
