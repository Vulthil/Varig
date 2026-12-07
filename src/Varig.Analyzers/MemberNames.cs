using Microsoft.CodeAnalysis;

namespace Varig.Analyzers;

// The names that the diagnostics give a member: Type.Property, Type.Method() and new Type().
internal static class MemberNames
{
    public static string Of(IPropertySymbol property) => $"{property.ContainingType.Name}.{property.Name}";

    public static string Of(IMethodSymbol method) => $"{ReceiverType(method).Name}.{method.Name}()";

    public static string OfCreation(ITypeSymbol type) => $"new {type.Name}()";

    // The type that a call names in code: an extension method is written as a call on its first parameter's type.
    public static ITypeSymbol ReceiverType(IMethodSymbol method)
    {
        var definition = method.ReducedFrom ?? method;
        return definition.IsExtensionMethod && definition.Parameters.Length > 0
            ? definition.Parameters[0].Type
            : method.ContainingType;
    }
}
