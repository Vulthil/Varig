namespace Varig.Runtime;

internal sealed record WorkflowRegistration(
    string Name,
    Type WorkflowType,
    Type InputType,
    Type ResultType,
    int Version,
    int MinimumVersion);
