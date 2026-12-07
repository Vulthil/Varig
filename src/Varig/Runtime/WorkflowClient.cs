using System.Text.Json;
using Varig.Storage;

namespace Varig.Runtime;

internal sealed class WorkflowClient(IWorkflowStore store, TimeProvider timeProvider, VarigOptions options) : IWorkflowClient
{
    public Task<WorkflowRun> StartAsync<TWorkflow>(
        string workflowId,
        object input,
        CancellationToken cancellationToken = default)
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
        var run = new WorkflowRun
        {
            Id = workflowId,
            WorkflowName = registration.Name,
            Input = JsonSerializer.Serialize(input, registration.InputType, options.JsonSerializerOptions),
            Status = WorkflowStatus.Pending,
            CreatedAt = now,
            WakeAt = now,
        };
        return store.CreateRunAsync(run, cancellationToken);
    }

    public Task<int> PublishEventAsync<TEvent>(
        string correlationKey,
        TEvent workflowEvent,
        CancellationToken cancellationToken = default)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(correlationKey);
        ArgumentNullException.ThrowIfNull(workflowEvent);
        var now = timeProvider.GetUtcNowInMicroseconds();
        var storedEvent = new WorkflowEvent(
            Guid.CreateVersion7(now),
            options.GetEventName(typeof(TEvent)),
            correlationKey,
            JsonSerializer.Serialize(workflowEvent, options.JsonSerializerOptions),
            now);
        return store.PublishEventAsync(storedEvent, cancellationToken);
    }

    public Task<WorkflowRun?> GetRunAsync(string workflowId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        return store.GetRunAsync(workflowId, cancellationToken);
    }
}
