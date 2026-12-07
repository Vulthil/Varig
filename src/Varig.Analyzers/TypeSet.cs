using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Varig.Analyzers;

// A set of types that matches each type in it, the types that derive from it, and the types that implement it.
internal sealed class TypeSet
{
    private readonly ImmutableArray<INamedTypeSymbol> _types;

    private TypeSet(ImmutableArray<INamedTypeSymbol> types) => _types = types;

    public bool IsEmpty => _types.IsEmpty;

    // A type that the compilation does not reference is left out: code cannot use it.
    public static TypeSet Find(Compilation compilation, params string[] metadataNames) =>
        new(metadataNames.Select(compilation.GetTypeByMetadataName).OfType<INamedTypeSymbol>().ToImmutableArray());

    public bool Contains(ITypeSymbol? type)
    {
        if (type is null)
        {
            return false;
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            if (IsListed(current))
            {
                return true;
            }
        }

        return type.AllInterfaces.Any(IsListed);
    }

    private bool IsListed(ITypeSymbol type) =>
        _types.Any(listed => SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, listed));
}
