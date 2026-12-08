namespace Varig.Runtime;

internal sealed record WorkflowRegistration(
    string Name,
    Type WorkflowType,
    Type InputType,
    int Version,
    int MinimumVersion);
