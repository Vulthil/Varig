using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Varig.Analyzers;

// The random numbers that VARIG003 reports: Random.Shared, new Random() without a seed, and every member of
// RandomNumberGenerator. A Random with a seed gives the same numbers for the same seed, so it is not reported; the
// diagnostic is on the Random that a workflow creates or reads, not on each call to it.
internal sealed class RandomnessApi : IStepOnlyApi
{
    private readonly INamedTypeSymbol _random;
    private readonly TypeSet _randomNumberGenerator;

    private RandomnessApi(INamedTypeSymbol random, TypeSet randomNumberGenerator)
    {
        _random = random;
        _randomNumberGenerator = randomNumberGenerator;
    }

    public static RandomnessApi? Find(Compilation compilation) =>
        compilation.GetTypeByMetadataName("System.Random") is { } random
            ? new RandomnessApi(random, TypeSet.Find(compilation, "System.Security.Cryptography.RandomNumberGenerator"))
            : null;

    public string? FindUse(IOperation operation) => operation switch
    {
        IPropertyReferenceOperation { Property: var property } when IsSharedRandom(property) || IsGenerator(property.ContainingType) =>
            MemberNames.Of(property),
        IInvocationOperation { TargetMethod: var method } when IsGenerator(MemberNames.ReceiverType(method)) =>
            MemberNames.Of(method),
        IObjectCreationOperation { Constructor: { Parameters.Length: 0 } constructor } when IsRandom(constructor.ContainingType) =>
            MemberNames.OfCreation(constructor.ContainingType),
        _ => null,
    };

    private bool IsSharedRandom(IPropertySymbol property) =>
        property.Name == "Shared" && IsRandom(property.ContainingType);

    private bool IsRandom(ITypeSymbol type) => SymbolEqualityComparer.Default.Equals(type, _random);

    private bool IsGenerator(ITypeSymbol type) => _randomNumberGenerator.Contains(type);
}
