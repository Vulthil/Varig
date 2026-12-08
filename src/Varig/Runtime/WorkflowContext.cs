using System.Text.Json;
using Microsoft.Extensions.Logging;
using Varig.Storage;

namespace Varig.Runtime;

internal sealed class WorkflowContext : IWorkflowContext
{
    private static readonly WorkflowError MissingError = new("Varig.MissingError", "The journal holds no error for this failure.");

    private readonly WorkflowRun _run;
    private readonly WorkflowLease _lease;
    private readonly Dictionary<string, JournalEntry> _journal;
    private readonly HashSet<string> _usedNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reservedNames = new(StringComparer.Ordinal);
    private readonly IWorkflowStore _store;
    private readonly TimeProvider _timeProvider;
    private readonly VarigOptions _options;
    private readonly ILogger _logger;
    private readonly CancellationToken _cancellationToken;
    private readonly TaskCompletionSource _halted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _operationInProgress;
    private int _haltRequested;

    public WorkflowContext(
        WorkflowRun run,
        WorkflowLease lease,
        IReadOnlyList<JournalEntry> journal,
        IWorkflowStore store,
        TimeProvider timeProvider,
        VarigOptions options,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        _run = run;
        _lease = lease;
        _journal = journal.ToDictionary(entry => entry.Name, StringComparer.Ordinal);
        _store = store;
        _timeProvider = timeProvider;
        _options = options;
        _logger = logger;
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
        return RunStepAsync(name, action, retryPolicy, nameReserved: false);
    }

    public bool TryReserveName(string name) => _usedNames.Add(name) && _reservedNames.Add(name);

    public Task RunUndoActionAsync(UndoAction action) =>
        RunStepAsync(action.Name, action.Action, action.RetryPolicy, nameReserved: true);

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
        var wait = new EventWait(name, _options.GetEventName(typeof(TEvent)), correlationKey);
        return RunOperationAsync(name, JournalEntryKind.EventWait, entry => ExecuteWaitAsync<TEvent>(wait, entry, timeout));
    }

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

    private Task<object?> RunStepAsync(string name, Func<StepContext, Task> action, RetryPolicy? retryPolicy, bool nameReserved) =>
        RunOperationAsync(
            name,
            JournalEntryKind.Step,
            nameReserved,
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
        RunOperationAsync(name, kind, nameReserved: false, operation);

    // An undo action's name was reserved when the workflow added it, so running the undo action takes the reservation
    // instead of the name, and a second run of the same undo action fails like any other second use of a name.
    private async Task<T> RunOperationAsync<T>(
        string name,
        JournalEntryKind kind,
        bool nameReserved,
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

            return await operation(entry).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _operationInProgress, 0);
        }
    }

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
                return await ParkAsync<TResult>(entry.DueAt, wait: null).ConfigureAwait(false);
            }

            startedAt = entry.StartedAt;
            attempt = entry.Attempt + 1;
        }

        while (true)
        {
            TResult result;
            try
            {
                result = await action(new StepContext(WorkflowId, name, attempt, _cancellationToken)).ConfigureAwait(false);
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
                    return await ParkAsync<TResult>(retryAt, wait: null).ConfigureAwait(false);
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

            return await ParkAsync<object?>(dueAt, wait: null).ConfigureAwait(false);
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

    private async Task<TEvent?> ExecuteWaitAsync<TEvent>(EventWait wait, JournalEntry? entry, TimeSpan timeout)
        where TEvent : class
    {
        if (entry is { Status: JournalEntryStatus.Completed })
        {
            Now = entry.FinishedAt ?? Now;
            return Deserialize<TEvent?>(entry.Result);
        }

        var startedAt = entry?.StartedAt ?? GetUtcNow();
        var dueAt = entry?.DueAt ?? startedAt + timeout;
        var workflowEvent = await FindEventAsync(wait).ConfigureAwait(false);
        var now = GetUtcNow();
        if (workflowEvent is null && dueAt > now)
        {
            if (entry is null)
            {
                await SaveAsync(new JournalEntry
                {
                    Name = wait.Name,
                    Kind = JournalEntryKind.EventWait,
                    Status = JournalEntryStatus.Started,
                    StartedAt = startedAt,
                    DueAt = dueAt,
                }).ConfigureAwait(false);
            }

            return await ParkAsync<TEvent?>(dueAt, wait).ConfigureAwait(false);
        }

        await SaveAsync(new JournalEntry
        {
            Name = wait.Name,
            Kind = JournalEntryKind.EventWait,
            Status = JournalEntryStatus.Completed,
            StartedAt = startedAt,
            DueAt = dueAt,
            FinishedAt = now,
            EventId = workflowEvent?.Id,
            Result = workflowEvent?.Payload,
        }).ConfigureAwait(false);
        Now = now;
        return Deserialize<TEvent?>(workflowEvent?.Payload);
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

    private async Task<WorkflowEvent?> FindEventAsync(EventWait wait)
    {
        try
        {
            return await _store.FindEventAsync(WorkflowId, wait.EventType, wait.CorrelationKey, _cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return await InterruptAsync<WorkflowEvent?>(exception).ConfigureAwait(false);
        }
    }

    private Task<T> ParkAsync<T>(DateTimeOffset? wakeAt, EventWait? wait)
    {
        Halt(new ParkRequest(wakeAt, wait is null ? [] : [wait]), interruption: null);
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
