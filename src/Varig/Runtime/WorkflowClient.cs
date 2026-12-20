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
        where TWorkflow : Workflow
    {
        using var activity = WorkflowTracing.StartRun(options.GetWorkflow(typeof(TWorkflow)).Name, workflowId);
        try
        {
            var run = runFactory.CreateRun<TWorkflow>(workflowId, input);
            return EnsureSameWorkflow(run, await store.CreateRunAsync(run, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception)
        {
            WorkflowTracing.RecordException(activity, exception);
            throw;
        }
    }

    public async Task<WorkflowRun> StartRunAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Status != WorkflowStatus.Pending || run.Lease is not null || run.ParentWorkflowId is not null)
        {
            throw new ArgumentException(
                $"Workflow run '{run.Id}' is not a new run. Start a run that IWorkflowRunFactory.CreateRun built.",
                nameof(run));
        }

        if (!WorkflowRunFactory.IsTopLevelId(run.Id))
        {
            throw WorkflowRunFactory.IdOfAChild(run.Id, nameof(run));
        }

        return EnsureSameWorkflow(run, await store.CreateRunAsync(run, cancellationToken).ConfigureAwait(false));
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

    public async Task<TResult> GetResultAsync<TResult>(string workflowId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        var run = await store.GetRunAsync(workflowId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No workflow run has the id '{workflowId}'.");
        if (run is not { Status: WorkflowStatus.Completed, Result: { } result })
        {
            var error = run.Error is { } failure ? $" {failure.Type}: {failure.Message}" : string.Empty;
            throw new InvalidOperationException($"Workflow run '{workflowId}' is {run.Status}, not Completed.{error}");
        }

        return JsonSerializer.Deserialize<TResult>(result, options.JsonSerializerOptions)!;
    }

    // A retry gets the run it started. A run of another workflow under the same id is no retry: the caller would read a
    // result of another type.
    private static WorkflowRun EnsureSameWorkflow(WorkflowRun run, WorkflowRun stored) =>
        stored.WorkflowName == run.WorkflowName
            ? stored
            : throw new InvalidOperationException(
                $"Workflow run '{run.Id}' is a run of '{stored.WorkflowName}', not of '{run.WorkflowName}'.");
}
