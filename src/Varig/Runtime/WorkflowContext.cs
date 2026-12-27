using System.Text.Json;
using Microsoft.Extensions.Logging;
using Varig.Storage;

namespace Varig.Runtime;

internal sealed class WorkflowContext : IWorkflowContext
{
    private static readonly WorkflowError MissingError = new()
    {
        Type = "Varig.MissingError",
        Message = "The journal holds no error for this failure.",
    };

    private readonly WorkflowRun _run;
    private readonly WorkflowLease _lease;
    private readonly Dictionary<string, JournalEntry> _journal;
    private readonly HashSet<string> _usedNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reservedNames = new(StringComparer.Ordinal);
    private readonly IWorkflowStore _store;
    private readonly WorkflowRunFactory _runFactory;
    private readonly MessageSignal _messageSignal;
    private readonly TimeProvider _timeProvider;
    private readonly VarigOptions _options;
    private readonly ExecutionTelemetry _telemetry;
    private readonly ILogger _logger;
    private readonly RunCancellation _cancellation;
    private readonly CancellationToken _cancellationToken;
    private readonly TaskCompletionSource _halted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _operationInProgress;
    private int _haltRequested;
    private bool _operationTakesCancel;

    public WorkflowContext(
        WorkflowRun run,
        WorkflowLease lease,
        IReadOnlyList<JournalEntry> journal,
        IWorkflowStore store,
        WorkflowRunFactory runFactory,
        MessageSignal messageSignal,
        TimeProvider timeProvider,
        VarigOptions options,
        ExecutionTelemetry telemetry,
        ILogger logger,
        RunCancellation cancellation,
        CancellationToken cancellationToken)
    {
        _run = run;
        _lease = lease;
        _journal = journal.ToDictionary(entry => entry.Name, StringComparer.Ordinal);
        _store = store;
        _runFactory = runFactory;
        _messageSignal = messageSignal;
        _timeProvider = timeProvider;
        _options = options;
        _telemetry = telemetry;
        _logger = logger;
        _cancellation = cancellation;
        _cancellationToken = cancellationToken;
        Now = run.CreatedAt;
        UndoActions = new UndoActionList(this);
    }

    public string WorkflowId => _run.Id;

    public int WorkflowVersion => _run.WorkflowVersion;

    public DateTimeOffset Now { get; private set; }

    public Task Halted => _halted.Task;

    public ParkRequest? ParkRequest { get; private set; }

    public Exception? Interruption { get; private set; }

    public UndoActionList UndoActions { get; }

    public Task<TResult> StepAsync<TResult>(string name, Func<StepContext, Task<TResult>> action, RetryPolicy? retryPolicy)
    {
        ArgumentNullException.ThrowIfNull(action);
        return RunOperationAsync(
            name,
            JournalEntryKind.Step,
            entry => ExecuteStepAsync(name, entry, action, retryPolicy ?? _options.DefaultRetryPolicy, hasResult: true));
    }

    public Task StepAsync(string name, Func<StepContext, Task> action, RetryPolicy? retryPolicy)
    {
        ArgumentNullException.ThrowIfNull(action);
        return RunStepAsync(name, action, retryPolicy, isUndoAction: false);
    }

    public bool TryReserveName(string name) => _usedNames.Add(name) && _reservedNames.Add(name);

    public Task RunUndoActionAsync(UndoAction action) =>
        RunStepAsync(action.Name, action.Action, action.RetryPolicy, isUndoAction: true);

    public Task SleepAsync(string name, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        return RunOperationAsync(name, JournalEntryKind.Timer, entry => ExecuteTimerAsync(name, entry, duration));
    }

    public Task<TEvent?> WaitForEventAsync<TEvent>(string name, string correlationKey, TimeSpan timeout)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(correlationKey);
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);
        var wait = new EventWait
        {
            Name = name,
            EventName = _options.GetEventName(typeof(TEvent)),
            CorrelationKey = correlationKey,
        };
        return RunOperationAsync(
            name,
            JournalEntryKind.EventWait,
            async entry =>
            {
                var result = await ExecuteWaitAsync(name, [wait], static taken => taken.Payload, entry, timeout).ConfigureAwait(false);
                return ReadEvent<TEvent>(name, result);
            });
    }

    public Task<object?> WaitForAnyEventAsync(string name, IReadOnlyList<ExpectedEvent> events, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);
        var eventTypes = GetEventTypesByName(events);
        var waits = events
            .Select((expected, index) => new EventWait
            {
                // A store keeps the waits of a run by name, so each one needs its own. An operation name has no ':', so
                // no other wait of the run has these names.
                Name = $"{name}:{index}",
                EventName = _options.GetEventName(expected.EventType),
                CorrelationKey = expected.CorrelationKey,
            })
            .ToList();
        return RunOperationAsync(
            name,
            JournalEntryKind.EventWait,
            async entry =>
            {
                var result = await ExecuteWaitAsync(
                    name,
                    waits,
                    static taken => NamedEventJson.Write(taken.EventName, taken.Payload),
                    entry,
                    timeout).ConfigureAwait(false);
                return ReadNamedEvent(name, result, eventTypes);
            });
    }

    public Task<ChildWorkflow<TResult>> StartChildAsync<TWorkflow, TResult>(string name, object input)
        where TWorkflow : Workflow
    {
        ArgumentNullException.ThrowIfNull(input);
        return RunOperationAsync(
            name,
            JournalEntryKind.ChildWorkflow,
            nameReserved: false,
            CancelPoint.WithoutEntry,
            entry => ExecuteStartChildAsync<TWorkflow, TResult>(name, entry, input));
    }

    // Parked runs find their children again by this id, so it never changes between versions of Varig.
    public static string GetChildWorkflowId(string parentWorkflowId, string name) => $"{parentWorkflowId}:{name}";

    public Task SendAsync<TMessage>(string name, TMessage message)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);
        return RunOperationAsync(name, JournalEntryKind.Message, entry => ExecuteSendAsync(name, entry, message));
    }

    // Consumers drop a second delivery by this id, perhaps one that an older Varig sent, so it never changes between
    // versions of Varig.
    public static string GetMessageId(string workflowId, string name) => $"{workflowId}:{name}";

    public static void ValidateName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Contains(':', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"The operation name '{name}' contains ':', which separates the workflow id from the operation name in an idempotency key.",
                nameof(name));
        }
    }

    public static InvalidOperationException NameInUse(string name) =>
        new($"Another durable operation of this run already has the name '{name}'. A name is unique within a run.");

    private static Task<T> Never<T>() =>
        // A halted run's workflow code waits on this task forever instead of seeing an exception, so a catch-all in
        // workflow code can never swallow a park or an interruption. The engine drops the run, and the garbage
        // collector frees the suspended code.
        new TaskCompletionSource<T>().Task;

    private Task<object?> RunStepAsync(string name, Func<StepContext, Task> action, RetryPolicy? retryPolicy, bool isUndoAction) =>
        RunOperationAsync(
            name,
            JournalEntryKind.Step,
            nameReserved: isUndoAction,
            isUndoAction ? CancelPoint.Never : CancelPoint.WithoutOutcome,
            entry => ExecuteStepAsync<object?>(
                name,
                entry,
                async step =>
                {
                    await action(step).ConfigureAwait(false);
                    return null;
                },
                retryPolicy ?? _options.DefaultRetryPolicy,
                hasResult: false));

    private Task<T> RunOperationAsync<T>(string name, JournalEntryKind kind, Func<JournalEntry?, Task<T>> operation) =>
        RunOperationAsync(name, kind, nameReserved: false, CancelPoint.WithoutOutcome, operation);

    // An undo action's name was reserved when the workflow added it, so running the undo action takes the reservation
    // instead of the name, and a second run of the same undo action fails like any other second use of a name.
    private async Task<T> RunOperationAsync<T>(
        string name,
        JournalEntryKind kind,
        bool nameReserved,
        CancelPoint cancelPoint,
        Func<JournalEntry?, Task<T>> operation)
    {
        ValidateName(name);
        if (_halted.Task.IsCompleted)
        {
            return await Never<T>().ConfigureAwait(false);
        }

        if (Interlocked.Exchange(ref _operationInProgress, 1) == 1)
        {
            throw new InvalidOperationException(
                $"The durable operation '{name}' started while another one runs. A workflow runs one durable operation at a time: await each one before the next one starts.");
        }

        try
        {
            if (nameReserved ? !_reservedNames.Remove(name) : !_usedNames.Add(name))
            {
                throw NameInUse(name);
            }

            var entry = _journal.GetValueOrDefault(name);
            if (entry is not null && entry.Kind != kind)
            {
                throw new InvalidOperationException(
                    $"The journal has a {entry.Kind} named '{name}', but the workflow now runs a {kind} with that name. Give the new operation a new name.");
            }

            _operationTakesCancel = IsCancelPoint(cancelPoint, entry);
            if (_operationTakesCancel && _cancellation.TryDeliver(WorkflowId, out var canceled))
            {
                throw canceled;
            }

            return await operation(entry).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _operationInProgress, 0);
        }
    }

    private static bool IsCancelPoint(CancelPoint cancelPoint, JournalEntry? entry) => cancelPoint switch
    {
        CancelPoint.WithoutEntry => entry is null,
        CancelPoint.WithoutOutcome => entry is null or { Status: JournalEntryStatus.Started },
        _ => false,
    };

    private async Task<TResult> ExecuteStepAsync<TResult>(
        string name,
        JournalEntry? entry,
        Func<StepContext, Task<TResult>> action,
        RetryPolicy retryPolicy,
        bool hasResult)
    {
        if (entry is { Status: JournalEntryStatus.Completed })
        {
            Now = entry.FinishedAt ?? Now;
            return hasResult ? Deserialize<TResult>(entry.Result) : default!;
        }

        if (entry is { Status: JournalEntryStatus.Failed })
        {
            Now = entry.FinishedAt ?? Now;
            throw new StepFailedException(name, entry.Attempt, entry.Error ?? MissingError);
        }

        var startedAt = GetUtcNow();
        var attempt = 1;
        if (entry is not null)
        {
            if (entry.DueAt > startedAt)
            {
                return await ParkAsync<TResult>(entry.DueAt, waits: []).ConfigureAwait(false);
            }

            startedAt = entry.StartedAt;
            attempt = entry.Attempt + 1;
        }

        while (true)
        {
            TResult result;
            try
            {
                result = await AttemptStepAsync(name, attempt, action).ConfigureAwait(false);
            }
            catch (Exception exception) when (_cancellationToken.IsCancellationRequested)
            {
                return await InterruptAsync<TResult>(
                    new OperationCanceledException("The engine stopped while a step ran.", exception, _cancellationToken))
                    .ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                Log.StepAttemptFailed(_logger, exception, WorkflowId, name, attempt);
                var failedAt = GetUtcNow();
                var error = WorkflowError.FromException(exception);
                if (retryPolicy.GetRetryDelay(attempt, exception) is not { } retryDelay)
                {
                    await SaveAsync(new JournalEntry
                    {
                        Name = name,
                        Kind = JournalEntryKind.Step,
                        Status = JournalEntryStatus.Failed,
                        StartedAt = startedAt,
                        Attempt = attempt,
                        FinishedAt = failedAt,
                        Error = error,
                    }).ConfigureAwait(false);
                    Now = failedAt;
                    throw new StepFailedException(name, attempt, error);
                }

                var retryAt = failedAt + retryDelay;
                await SaveAsync(new JournalEntry
                {
                    Name = name,
                    Kind = JournalEntryKind.Step,
                    Status = JournalEntryStatus.Started,
                    StartedAt = startedAt,
                    Attempt = attempt,
                    DueAt = retryAt,
                    Error = error,
                }).ConfigureAwait(false);
                if (retryAt > failedAt)
                {
                    return await ParkAsync<TResult>(retryAt, waits: []).ConfigureAwait(false);
                }

                attempt++;
                continue;
            }

            var finishedAt = GetUtcNow();
            await SaveAsync(new JournalEntry
            {
                Name = name,
                Kind = JournalEntryKind.Step,
                Status = JournalEntryStatus.Completed,
                StartedAt = startedAt,
                Attempt = attempt,
                FinishedAt = finishedAt,
                Result = hasResult ? JsonSerializer.Serialize(result, _options.JsonSerializerOptions) : null,
            }).ConfigureAwait(false);
            Now = finishedAt;
            return result;
        }
    }

    private async Task<TResult> AttemptStepAsync<TResult>(string name, int attempt, Func<StepContext, Task<TResult>> action)
    {
        var startedAt = _timeProvider.GetTimestamp();
        using var activity = WorkflowTracing.StartStep(_run, name, attempt);
        try
        {
            var result = await action(new StepContext
            {
                WorkflowId = WorkflowId,
                StepName = name,
                Attempt = attempt,
                CancellationToken = _cancellationToken,
            }).ConfigureAwait(false);
            _telemetry.StepAttempted(_timeProvider.GetElapsedTime(startedAt), exception: null);
            return result;
        }
        catch (Exception exception)
        {
            WorkflowTracing.RecordException(activity, exception);
            _telemetry.StepAttempted(_timeProvider.GetElapsedTime(startedAt), exception);
            throw;
        }
    }

    private async Task<object?> ExecuteTimerAsync(string name, JournalEntry? entry, TimeSpan duration)
    {
        if (entry is { Status: JournalEntryStatus.Completed })
        {
            Now = entry.FinishedAt ?? Now;
            return null;
        }

        var now = GetUtcNow();
        var startedAt = entry?.StartedAt ?? now;
        var dueAt = entry?.DueAt ?? startedAt + duration;
        if (dueAt > now)
        {
            if (entry is null)
            {
                await SaveAsync(new JournalEntry
                {
                    Name = name,
                    Kind = JournalEntryKind.Timer,
                    Status = JournalEntryStatus.Started,
                    StartedAt = startedAt,
                    DueAt = dueAt,
                }).ConfigureAwait(false);
            }

            return await ParkAsync<object?>(dueAt, waits: []).ConfigureAwait(false);
        }

        await SaveAsync(new JournalEntry
        {
            Name = name,
            Kind = JournalEntryKind.Timer,
            Status = JournalEntryStatus.Completed,
            StartedAt = startedAt,
            DueAt = dueAt,
            FinishedAt = now,
        }).ConfigureAwait(false);
        Now = now;
        return null;
    }

    private Dictionary<string, Type> GetEventTypesByName(IReadOnlyList<ExpectedEvent> events)
    {
        if (events.Count == 0)
        {
            throw new ArgumentException("The wait expects no event. Give it at least one.", nameof(events));
        }

        var eventTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var eventType in events.Select(expected => expected.EventType))
        {
            var eventName = _options.GetEventName(eventType);
            if (!eventTypes.TryAdd(eventName, eventType) && eventTypes[eventName] != eventType)
            {
                throw new ArgumentException(
                    $"'{eventTypes[eventName]}' and '{eventType}' have the same event name, '{eventName}'. Register another name for one of them with AddEvent in AddVarig.",
                    nameof(events));
            }
        }

        return eventTypes;
    }

    private async Task<string?> ExecuteWaitAsync(
        string name,
        IReadOnlyList<EventWait> waits,
        Func<WorkflowEvent, string> writeResult,
        JournalEntry? entry,
        TimeSpan timeout)
    {
        if (entry is { Status: JournalEntryStatus.Completed })
        {
            Now = entry.FinishedAt ?? Now;
            return entry.Result;
        }

        var startedAt = entry?.StartedAt ?? GetUtcNow();
        var dueAt = entry?.DueAt ?? startedAt + timeout;
        var workflowEvent = await FindFirstEventAsync(waits).ConfigureAwait(false);
        var now = GetUtcNow();
        if (workflowEvent is null && dueAt > now)
        {
            if (entry is null)
            {
                await SaveAsync(new JournalEntry
                {
                    Name = name,
                    Kind = JournalEntryKind.EventWait,
                    Status = JournalEntryStatus.Started,
                    StartedAt = startedAt,
                    DueAt = dueAt,
                }).ConfigureAwait(false);
            }

            return await ParkAsync<string?>(dueAt, waits).ConfigureAwait(false);
        }

        var result = workflowEvent is null ? null : writeResult(workflowEvent);
        await SaveAsync(new JournalEntry
        {
            Name = name,
            Kind = JournalEntryKind.EventWait,
            Status = JournalEntryStatus.Completed,
            StartedAt = startedAt,
            DueAt = dueAt,
            FinishedAt = now,
            EventId = workflowEvent?.Id,
            Result = result,
        }).ConfigureAwait(false);
        if (workflowEvent is not null)
        {
            _telemetry.TookEvent(workflowEvent);
        }

        Now = now;
        return result;
    }

    private TEvent? ReadEvent<TEvent>(string name, string? result)
        where TEvent : class =>
        result is not null && NamedEventJson.IsNamedEvent(result)
            ? throw new InvalidOperationException(
                $"The wait '{name}' waited for any of several events when it took its event, but the workflow now waits for one event with that name. Give the new wait a new name, and keep the old one for older runs with a workflow version.")
            : Deserialize<TEvent?>(result);

    private object? ReadNamedEvent(string name, string? result, Dictionary<string, Type> eventTypes)
    {
        if (result is null)
        {
            return null;
        }

        if (!NamedEventJson.IsNamedEvent(result))
        {
            throw new InvalidOperationException(
                $"The wait '{name}' waited for one event when it took its event, but the workflow now waits for any of several events with that name. Give the new wait a new name, and keep the old one for older runs with a workflow version.");
        }

        var (eventName, payload) = NamedEventJson.Read(result);
        return eventTypes.TryGetValue(eventName, out var eventType)
            ? JsonSerializer.Deserialize(payload, eventType, _options.JsonSerializerOptions)
            : throw new InvalidOperationException(
                $"The wait '{name}' took an event named '{eventName}', but the workflow no longer expects one there. Keep its type in the wait for older runs, or register the type's old name with AddEvent in AddVarig.");
    }

    // The child is created before its journal entry, so a crash between the two leaves a child that the replay finds by
    // its id, never a journal entry without a child.
    private async Task<ChildWorkflow<TResult>> ExecuteStartChildAsync<TWorkflow, TResult>(
        string name,
        JournalEntry? entry,
        object input)
        where TWorkflow : Workflow
    {
        var registration = _options.GetWorkflow(typeof(TWorkflow));
        if (registration.ResultType != typeof(TResult))
        {
            throw new InvalidOperationException(
                $"The result of '{registration.Name}' is '{registration.ResultType}', not '{typeof(TResult)}'.");
        }

        var childWorkflowId = GetChildWorkflowId(WorkflowId, name);
        if (entry is null)
        {
            await CreateChildRunAsync<TWorkflow>(name, childWorkflowId, registration.Name, input).ConfigureAwait(false);

            entry = new JournalEntry
            {
                Name = name,
                Kind = JournalEntryKind.ChildWorkflow,
                Status = JournalEntryStatus.Started,
                StartedAt = GetUtcNow(),
            };
            await SaveAsync(entry).ConfigureAwait(false);
        }

        Now = entry.StartedAt;
        _reservedNames.Add(name);
        return new ChildWorkflow<TResult>(name, childWorkflowId, () => WaitForChildAsync<TResult>(name, childWorkflowId));
    }

    // The child run keeps the trace context of its start span, so its executions show under the parent's execution.
    private async Task CreateChildRunAsync<TWorkflow>(string name, string childWorkflowId, string workflowName, object input)
        where TWorkflow : Workflow
    {
        using var activity = WorkflowTracing.StartRun(workflowName, childWorkflowId);
        var child = _runFactory.CreateChildRun<TWorkflow>(childWorkflowId, WorkflowId, input);
        var stored = await CreateRunAsync(child).ConfigureAwait(false);
        if (stored.ParentWorkflowId != WorkflowId || stored.WorkflowName != child.WorkflowName)
        {
            throw new InvalidOperationException(
                $"The store holds a run with the id '{childWorkflowId}' that is not the child '{name}' of this run.");
        }
    }

    // The wait shares the name of the start, which reserved the name for it.
    private Task<TResult> WaitForChildAsync<TResult>(string name, string childWorkflowId) =>
        RunOperationAsync(
            name,
            JournalEntryKind.ChildWorkflow,
            nameReserved: true,
            CancelPoint.WithoutOutcome,
            entry => ExecuteChildWaitAsync<TResult>(name, childWorkflowId, entry));

    private async Task<TResult> ExecuteChildWaitAsync<TResult>(string name, string childWorkflowId, JournalEntry? entry)
    {
        if (entry is { Status: JournalEntryStatus.Completed })
        {
            Now = entry.FinishedAt ?? Now;
            return Deserialize<TResult>(entry.Result);
        }

        if (entry is { Status: JournalEntryStatus.Failed })
        {
            Now = entry.FinishedAt ?? Now;
            throw new ChildWorkflowFailedException(name, childWorkflowId, entry.Error ?? MissingError);
        }

        var wait = new EventWait
        {
            Name = name,
            EventName = WorkflowEvent.ChildFinishedEventName,
            CorrelationKey = childWorkflowId,
        };
        var finished = await FindEventAsync(wait).ConfigureAwait(false);
        if (finished is null)
        {
            return await ParkAsync<TResult>(wakeAt: null, [wait]).ConfigureAwait(false);
        }

        var child = await GetRunAsync(childWorkflowId).ConfigureAwait(false);
        var now = GetUtcNow();
        var finishedEntry = new JournalEntry
        {
            Name = name,
            Kind = JournalEntryKind.ChildWorkflow,
            StartedAt = entry?.StartedAt ?? now,
            FinishedAt = now,
            EventId = finished.Id,
        };
        switch (child?.Status)
        {
            case WorkflowStatus.Completed:
                await SaveAsync(finishedEntry with { Status = JournalEntryStatus.Completed, Result = child.Result }).ConfigureAwait(false);
                Now = now;
                return Deserialize<TResult>(child.Result);
            case WorkflowStatus.Failed or WorkflowStatus.Canceled:
                var error = child.Error ?? MissingError;
                await SaveAsync(finishedEntry with { Status = JournalEntryStatus.Failed, Error = error }).ConfigureAwait(false);
                Now = now;
                throw new ChildWorkflowFailedException(name, childWorkflowId, error);
            default:
                throw new InvalidOperationException(
                    $"The child run '{childWorkflowId}' published that it finished, but the store holds it as {child?.Status.ToString() ?? "missing"}.");
        }
    }

    private async Task<object?> ExecuteSendAsync<TMessage>(string name, JournalEntry? entry, TMessage message)
    {
        if (entry is { Status: JournalEntryStatus.Completed })
        {
            Now = entry.FinishedAt ?? Now;
            return null;
        }

        var messageName = _options.GetMessageName(typeof(TMessage));
        var now = GetUtcNow();
        var sent = new JournalEntry
        {
            Name = name,
            Kind = JournalEntryKind.Message,
            Status = JournalEntryStatus.Completed,
            StartedAt = now,
            FinishedAt = now,
        };
        var outboxMessage = WorkflowTracing.WithCurrentTrace(new OutboxMessage
        {
            Id = GetMessageId(WorkflowId, name),
            WorkflowId = WorkflowId,
            MessageName = messageName,
            Payload = JsonSerializer.Serialize(message, _options.JsonSerializerOptions),
            CreatedAt = now,
            DueAt = now,
        });
        try
        {
            await _store.SaveMessageAsync(_lease, sent, outboxMessage, _cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await InterruptAsync<object?>(exception).ConfigureAwait(false);
        }

        _journal[name] = sent;
        _messageSignal.Notify();
        Now = now;
        return null;
    }

    private async Task SaveAsync(JournalEntry entry)
    {
        try
        {
            await _store.SaveJournalEntryAsync(_lease, entry, _cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await InterruptAsync<object?>(exception).ConfigureAwait(false);
        }

        _journal[entry.Name] = entry;
    }

    private async Task<WorkflowEvent?> FindFirstEventAsync(IReadOnlyList<EventWait> waits)
    {
        WorkflowEvent? first = null;
        foreach (var wait in waits)
        {
            var found = await FindEventAsync(wait).ConfigureAwait(false);
            if (first is null || found?.PublishedAt < first.PublishedAt)
            {
                first = found;
            }
        }

        return first;
    }

    private async Task<WorkflowEvent?> FindEventAsync(EventWait wait)
    {
        try
        {
            return await _store.FindEventAsync(WorkflowId, wait.EventName, wait.CorrelationKey, _cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return await InterruptAsync<WorkflowEvent?>(exception).ConfigureAwait(false);
        }
    }

    private async Task<WorkflowRun> CreateRunAsync(WorkflowRun run)
    {
        try
        {
            return await _store.CreateRunAsync(run, _cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return await InterruptAsync<WorkflowRun>(exception).ConfigureAwait(false);
        }
    }

    private async Task<WorkflowRun?> GetRunAsync(string workflowId)
    {
        try
        {
            return await _store.GetRunAsync(workflowId, _cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return await InterruptAsync<WorkflowRun?>(exception).ConfigureAwait(false);
        }
    }

    private Task<T> ParkAsync<T>(DateTimeOffset? wakeAt, IReadOnlyList<EventWait> waits)
    {
        // A run that parks before it took a cancel request that came during the execution must not wait out the park
        // to take it. A park at an operation that never takes the cancel (an undo action) must not wake for it: the
        // next execution would park there again without taking it, and wake again at once.
        var wakeOnCancel = _operationTakesCancel && !_cancellation.IsDelivered;
        Halt(new ParkRequest(wakeAt, waits, wakeOnCancel), interruption: null);
        return Never<T>();
    }

    private Task<T> InterruptAsync<T>(Exception interruption)
    {
        Halt(parkRequest: null, interruption);
        return Never<T>();
    }

    private void Halt(ParkRequest? parkRequest, Exception? interruption)
    {
        if (Interlocked.Exchange(ref _haltRequested, 1) == 1)
        {
            return;
        }

        ParkRequest = parkRequest;
        Interruption = interruption;
        _halted.SetResult();
    }

    private T Deserialize<T>(string? json) =>
        json is null ? default! : JsonSerializer.Deserialize<T>(json, _options.JsonSerializerOptions)!;

    private DateTimeOffset GetUtcNow() => _timeProvider.GetUtcNowInMicroseconds();
}
