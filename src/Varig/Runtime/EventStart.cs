namespace Varig.Runtime;

// Both selectors get the event and its correlation key.
internal sealed record EventStart(
    Func<object, string, string?> ReadWorkflowId,
    Func<object, string, object?> ReadInput,
    Func<IWorkflowRunFactory, string, object, WorkflowRun> CreateRun);
