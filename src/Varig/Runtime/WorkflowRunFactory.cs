using System.Text.Json;

namespace Varig.Runtime;

internal sealed class WorkflowRunFactory(TimeProvider timeProvider, VarigOptions options) : IWorkflowRunFactory
{
    public WorkflowRun CreateRun<TWorkflow>(string workflowId, object input)
        where TWorkflow : Workflow
    {
        ValidateWorkflowId(workflowId);
        return Create(typeof(TWorkflow), workflowId, input);
    }

    public WorkflowRun CreateChildRun<TWorkflow>(string childWorkflowId, string parentWorkflowId, object input)
        where TWorkflow : Workflow =>
        Create(typeof(TWorkflow), childWorkflowId, input) with { ParentWorkflowId = parentWorkflowId };

    // The id of a child is {ParentId}:{ChildName}. A top-level id without ':' can never be one, so a start never takes
    // the id of a child that a parent starts later.
    public static void ValidateWorkflowId(string workflowId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workflowId);
        if (!IsTopLevelId(workflowId))
        {
            throw IdOfAChild(workflowId, nameof(workflowId));
        }
    }

    public static bool IsTopLevelId(string workflowId) => !workflowId.Contains(':', StringComparison.Ordinal);

    public static ArgumentException IdOfAChild(string workflowId, string parameterName) =>
        new(
            $"The workflow id '{workflowId}' contains ':', which separates the parent's id from the child's name in the id of a child workflow.",
            parameterName);

    private WorkflowRun Create(Type workflowType, string workflowId, object input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var registration = options.GetWorkflow(workflowType);
        if (!registration.InputType.IsInstanceOfType(input))
        {
            throw new ArgumentException(
                $"The input of '{registration.Name}' is '{registration.InputType}', not '{input.GetType()}'.",
                nameof(input));
        }

        var now = timeProvider.GetUtcNowInMicroseconds();
        return WorkflowTracing.WithCurrentTrace(new WorkflowRun
        {
            Id = workflowId,
            WorkflowName = registration.Name,
            WorkflowVersion = registration.Version,
            Input = JsonSerializer.Serialize(input, registration.InputType, options.JsonSerializerOptions),
            Status = WorkflowStatus.Pending,
            CreatedAt = now,
            WakeAt = now,
        });
    }
}
