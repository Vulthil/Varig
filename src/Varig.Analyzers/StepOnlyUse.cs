using Microsoft.CodeAnalysis;

namespace Varig.Analyzers;

internal sealed class StepOnlyUse
{
    public StepOnlyUse(ISymbol unit, Location location, string member)
    {
        Unit = unit;
        Location = location;
        Member = member;
    }

    public ISymbol Unit { get; }

    public Location Location { get; }

    public string Member { get; }
}
