using System.Text.Json;
using Varig.Storage;

namespace Varig.Runtime;

internal sealed class WorkflowRunFactory(TimeProvider timeProvider, VarigOptions options) : IWorkflowRunFactory
{
    public WorkflowRun CreateRun<TWorkflow>(string workflowId, object input)
        where TWorkflow : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workflowId);
        ArgumentNullException.ThrowIfNull(input);
        var registration = options.GetWorkflow(typeof(TWorkflow));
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
