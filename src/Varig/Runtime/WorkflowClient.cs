using System.Text.Json;
using Varig.Storage;

namespace Varig.Runtime;

internal sealed class WorkflowClient(
    IWorkflowStore store,
    IWorkflowRunFactory runFactory,
    TimeProvider timeProvider,
    VarigOptions options)
    : IWorkflowClient
{
    public async Task<WorkflowRun> StartAsync<TWorkflow>(
        string workflowId,
        object input,
        CancellationToken cancellationToken = default)
        where TWorkflow : class
    {
        using var activity = WorkflowTracing.StartRun(options.GetWorkflow(typeof(TWorkflow)).Name, workflowId);
        try
        {
            return await store
                .CreateRunAsync(runFactory.CreateRun<TWorkflow>(workflowId, input), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            WorkflowTracing.RecordException(activity, exception);
            throw;
        }
    }

    public Task<WorkflowRun> StartRunAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Status != WorkflowStatus.Pending || run.Lease is not null || run.ParentWorkflowId is not null)
        {
            throw new ArgumentException(
                $"Workflow run '{run.Id}' is not a new run. Start a run that IWorkflowRunFactory.CreateRun built.",
                nameof(run));
        }

        return store.CreateRunAsync(run, cancellationToken);
    }

    public async Task<int> PublishEventAsync<TEvent>(
        string correlationKey,
        TEvent workflowEvent,
        CancellationToken cancellationToken = default)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(correlationKey);
        ArgumentNullException.ThrowIfNull(workflowEvent);
        var eventName = options.GetEventName(typeof(TEvent));
        using var activity = WorkflowTracing.StartPublish(eventName, correlationKey);
        var now = timeProvider.GetUtcNowInMicroseconds();
        var storedEvent = WorkflowTracing.WithCurrentTrace(new WorkflowEvent
        {
            Id = Guid.CreateVersion7(now),
            EventName = eventName,
            CorrelationKey = correlationKey,
            Payload = JsonSerializer.Serialize(workflowEvent, options.JsonSerializerOptions),
            PublishedAt = now,
        });
        try
        {
            return await store.PublishEventAsync(storedEvent, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            WorkflowTracing.RecordException(activity, exception);
            throw;
        }
    }

    public Task<int> ReceiveEventAsync<TEvent>(
        TEvent workflowEvent,
        string? messageId,
        CancellationToken cancellationToken = default)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(workflowEvent);
        var correlationKey = options.GetCorrelationKey(typeof(TEvent), workflowEvent);
        var eventName = options.GetEventName(typeof(TEvent));
        var now = timeProvider.GetUtcNowInMicroseconds();
        var eventId = messageId is null
            ? Guid.CreateVersion7(now)
            : WorkflowContextExtensions.CreateReceivedEventId(eventName, messageId);
        var storedEvent = WorkflowTracing.WithCurrentTrace(new WorkflowEvent
        {
            Id = eventId,
            EventName = eventName,
            CorrelationKey = correlationKey,
            Payload = JsonSerializer.Serialize(workflowEvent, options.JsonSerializerOptions),
            PublishedAt = now,
        });
        return store.PublishEventAsync(storedEvent, cancellationToken);
    }

    public Task<bool> CancelAsync(string workflowId, string? reason = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        return store.RequestCancelAsync(workflowId, reason, timeProvider.GetUtcNowInMicroseconds(), cancellationToken);
    }

    public Task<bool> DeleteRunAsync(string workflowId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        return store.DeleteRunAsync(workflowId, cancellationToken);
    }

    public Task<WorkflowRun?> GetRunAsync(string workflowId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        return store.GetRunAsync(workflowId, cancellationToken);
    }
}
