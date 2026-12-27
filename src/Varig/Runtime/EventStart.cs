namespace Varig.Runtime;

internal sealed record EventStart(
    Func<object, string?> ReadWorkflowId,
    Func<object, object?> ReadInput,
    Func<IWorkflowRunFactory, string, object, WorkflowRun> CreateRun);
