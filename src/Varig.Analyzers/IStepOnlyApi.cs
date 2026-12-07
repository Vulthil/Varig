using Microsoft.CodeAnalysis;

namespace Varig.Analyzers;

// An API that workflow code may use only inside a step: it gives another result on a replay, or does work that a replay
// does again. Each rule has one.
internal interface IStepOnlyApi
{
    // Returns the member that a property reference, an invocation or an object creation uses, as the diagnostic names
    // it, or null when the operation does not use the API.
    string? FindUse(IOperation operation);
}
