using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Varig.Messaging;
using Varig.Runtime;
using Varig.Storage;

namespace Varig;

/// <summary>
/// Executes workflow runs that are due: it leases them from the <see cref="IWorkflowStore"/>, replays each one, and
/// stores where it ends: completed, failed, or parked until a timer or an event wakes it.
/// </summary>
/// <remarks>
/// <para>
/// In a .NET host, the background worker that <see cref="VarigServiceCollectionExtensions.AddVarig"/> registers executes
/// due runs. Without one, or with <see cref="VarigBuilder.WorkerEnabled"/> turned off, call
/// <see cref="ExecuteDueRunsAsync"/> whenever you want to make progress, for example from a scheduled function.
/// Instances that share a store can execute runs at the same time: the lease gives each run to one instance at a time.
/// </para>
/// <para>
/// While a run executes, the engine renews its lease. When the engine cannot renew it, it cancels the step's
/// <see cref="StepContext.CancellationToken"/> and stops the run, so that two instances never execute it at once.
/// </para>
/// <para>
/// A store failure never fails a run. The engine stops the execution, gives up the lease, and the run resumes from its
/// journal the next time an instance leases it.
/// </para>
/// <para>
/// The engine also relays the messages that runs send: <see cref="SendDueMessagesAsync"/> hands the due messages in the
/// outbox to the registered <see cref="IMessageTransport"/>. The background worker calls it too.
/// </para>
/// <para>
/// <see cref="DeleteExpiredRunsAsync"/> deletes the runs that finished before the retention period. The background
/// worker calls it once an hour.
/// </para>
/// </remarks>
public sealed class WorkflowEngine
{
    // Another instance of a rolling deploy may know the workflow or the run's version, and a later deploy can support an
    // old version again, so the run waits instead of failing. Parking it for a while keeps this instance from leasing
    // it again in a tight loop.
    private static readonly TimeSpan UnsupportedRunDelay = TimeSpan.FromMinutes(1);

    // A broker that is down for long gets a try every few minutes, not a flood of retries when it comes back.
    private static readonly TimeSpan MaxSendRetryDelay = TimeSpan.FromMinutes(5);

    private readonly IWorkflowStore _store;
    private readonly IWorkflowRunFactory _runFactory;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IMessageTransport? _transport;
    private readonly MessageSignal _messageSignal;
    private readonly TimeProvider _timeProvider;
    private readonly VarigOptions _options;
    private readonly VarigMetrics _metrics;
    private readonly ILogger _logger;

    internal WorkflowEngine(
        IWorkflowStore store,
        IWorkflowRunFactory runFactory,
        IServiceScopeFactory scopeFactory,
        IMessageTransport? transport,
        MessageSignal messageSignal,
        TimeProvider timeProvider,
        VarigOptions options,
        VarigMetrics metrics,
        ILoggerFactory loggerFactory)
    {
        _store = store;
        _runFactory = runFactory;
        _scopeFactory = scopeFactory;
        _transport = transport;
        _messageSignal = messageSignal;
        _timeProvider = timeProvider;
        _options = options;
        _metrics = metrics;
        _logger = loggerFactory.CreateLogger<WorkflowEngine>();
    }

    /// <summary>
    /// Leases up to <paramref name="maxCount"/> due runs and executes them one after another, each until it completes,
    /// fails, or parks.
    /// </summary>
    /// <param name="maxCount">The most runs to execute.</param>
    /// <param name="cancellationToken">
    /// A token that stops the engine. A run that is executing stops at its current operation and gives up its lease, so
    /// it resumes on the next lease.
    /// </param>
    /// <returns>The number of runs the engine leased; 0 when no run was due.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCount"/> is less than 1.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<int> ExecuteDueRunsAsync(int maxCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        var runs = await AcquireDueRunsAsync(maxCount, cancellationToken).ConfigureAwait(false);
        foreach (var run in runs)
        {
            await ExecuteLeasedRunAsync(run, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return runs.Count;
    }

    /// <summary>
    /// Deletes the runs that finished before the <see cref="VarigBuilder.FinishedRunRetention"/> period, with their
    /// journals, and the events published before it that no unfinished run can take.
    /// </summary>
    /// <param name="cancellationToken">A token that stops the delete. The next call deletes what this one left.</param>
    /// <returns>
    /// The number of runs deleted; 0 when <see cref="VarigBuilder.FinishedRunRetention"/> is <see langword="null"/>.
    /// </returns>
    /// <remarks>
    /// The background worker deletes once an hour. With <see cref="VarigBuilder.WorkerEnabled"/> turned off, call it on
    /// your own schedule. It deletes in batches of 1,000 rows until no expired row is left. It keeps a finished child of
    /// an unfinished parent, because the parent reads the child's result, and an event that an unfinished run can still
    /// take.
    /// </remarks>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public Task<int> DeleteExpiredRunsAsync(CancellationToken cancellationToken) =>
        _options.FinishedRunRetention is { } retention
            ? RunRetention.DeleteExpiredAsync(_store, retention, _timeProvider, _logger, cancellationToken)
            : Task.FromResult(0);

    /// <summary>
    /// Leases up to <paramref name="maxCount"/> due messages in the outbox and hands them to the registered
    /// <see cref="IMessageTransport"/>, one after another.
    /// </summary>
    /// <param name="maxCount">The most messages to send.</param>
    /// <param name="cancellationToken">A token that stops the relay. A message whose send it stops goes out again later.</param>
    /// <returns>The number of messages the engine leased; 0 when no message was due.</returns>
    /// <remarks>
    /// The engine removes each message that the transport took. A failed send stays in the outbox, and is due again
    /// after a delay that starts at one second and doubles up to five minutes. A message whose name this instance does
    /// not know waits a minute, because another instance may know it.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCount"/> is less than 1.</exception>
    /// <exception cref="InvalidOperationException">No <see cref="IMessageTransport"/> is registered.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<int> SendDueMessagesAsync(int maxCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        var transport = _transport ?? throw new InvalidOperationException(
            "No IMessageTransport is registered, so the outbox has nowhere to send its messages. Register a message transport in AddVarig.");
        var messages = await _store
            .AcquireDueMessagesAsync(
                _options.Owner,
                _timeProvider.GetUtcNowInMicroseconds(),
                _options.LeaseDuration,
                maxCount,
                cancellationToken)
            .ConfigureAwait(false);
        foreach (var message in messages)
        {
            await SendAsync(transport, message, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return messages.Count;
    }

    internal Task<IReadOnlyList<WorkflowRun>> AcquireDueRunsAsync(int maxCount, CancellationToken cancellationToken) =>
        _store.AcquireDueRunsAsync(
            _options.Owner,
            _timeProvider.GetUtcNowInMicroseconds(),
            _options.LeaseDuration,
            maxCount,
            cancellationToken);

    internal async Task ExecuteLeasedRunAsync(WorkflowRun run, CancellationToken cancellationToken)
    {
        var lease = run.Lease ?? throw new InvalidOperationException(
            $"The store returned workflow run '{run.Id}' without a lease.");
        if (cancellationToken.IsCancellationRequested)
        {
            await ReleaseAsync(lease).ConfigureAwait(false);
            return;
        }

        await ExecuteAsync(run, lease, cancellationToken).ConfigureAwait(false);
    }

    private static TimeSpan GetSendRetryDelay(int attempt) =>
        TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt - 1), MaxSendRetryDelay.TotalSeconds));

    private async Task SendAsync(IMessageTransport transport, OutboxMessage message, CancellationToken cancellationToken)
    {
        var lease = message.Lease ?? throw new InvalidOperationException(
            $"The store returned outbox message '{message.Id}' without a lease.");
        if (!_options.TryGetMessageType(message.MessageName, out var messageType))
        {
            Log.MessageNameUnknown(_logger, message.Id, message.MessageName);
            await _store
                .RetryMessageAsync(
                    lease,
                    _timeProvider.GetUtcNowInMicroseconds() + UnsupportedRunDelay,
                    $"The message name '{message.MessageName}' is not registered on this instance.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        using var activity = WorkflowTracing.StartSend(message);
        try
        {
            var outgoing = new OutgoingMessage
            {
                MessageId = message.Id,
                WorkflowId = message.WorkflowId,
                MessageName = message.MessageName,
                MessageType = messageType,
                Message = JsonSerializer.Deserialize(message.Payload, messageType, _options.JsonSerializerOptions)!,
                Payload = message.Payload,
                CreatedAt = message.CreatedAt,
            };
            await transport.SendAsync(outgoing, cancellationToken).ConfigureAwait(false);
            _metrics.MessageSent(message.MessageName, exception: null);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            WorkflowTracing.RecordException(activity, exception);
            _metrics.MessageSent(message.MessageName, exception);
            var attempt = message.Attempts + 1;
            var delay = GetSendRetryDelay(attempt);
            Log.MessageSendFailed(_logger, exception, message.Id, attempt, delay);
            await _store
                .RetryMessageAsync(
                    lease,
                    _timeProvider.GetUtcNowInMicroseconds() + delay,
                    $"{exception.GetType().FullName}: {exception.Message}",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await _store.CompleteMessageAsync(lease, cancellationToken).ConfigureAwait(false);
    }

    private static Exception ToInterruption(LeaseRenewal renewal, Exception exception) =>
        renewal.IsLeaseLost ? new LeaseLostException(renewal.Lease) : exception;

    private static void ObserveAbandoned(Task task) =>
        _ = task.ContinueWith(
            static abandoned => _ = abandoned.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private async Task ExecuteAsync(WorkflowRun run, WorkflowLease lease, CancellationToken cancellationToken)
    {
        using var telemetry = new ExecutionTelemetry(run, _metrics, _timeProvider);
        try
        {
            if (FindSupportedWorkflow(run) is not { } registration)
            {
                // This instance cannot deliver a cancel, so a cancel request must not wake the run every time it parks.
                await _store
                    .ParkRunAsync(
                        lease,
                        _timeProvider.GetUtcNowInMicroseconds() + UnsupportedRunDelay,
                        [],
                        wakeOnCancel: false,
                        cancellationToken)
                    .ConfigureAwait(false);
                telemetry.Parked();
                return;
            }

            var journal = await _store.GetJournalAsync(run.Id, cancellationToken).ConfigureAwait(false);
            var cancellation = new RunCancellation(run);
            var renewal = new LeaseRenewal(
                _store,
                lease,
                _timeProvider,
                _options.LeaseDuration,
                _logger,
                cancellation,
                cancellationToken);
            await using (renewal.ConfigureAwait(false))
            {
                await ExecuteWorkflowAsync(run, lease, registration, journal, cancellation, renewal, telemetry, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            await HandleInterruptionAsync(run.Id, lease, exception, telemetry, cancellationToken).ConfigureAwait(false);
        }
    }

    private WorkflowRegistration? FindSupportedWorkflow(WorkflowRun run)
    {
        if (!_options.TryGetWorkflow(run.WorkflowName, out var registration))
        {
            Log.WorkflowNotRegistered(_logger, run.Id, run.WorkflowName);
            return null;
        }

        if (run.WorkflowVersion > registration.Version)
        {
            Log.WorkflowVersionUnknown(_logger, run.Id, run.WorkflowVersion, run.WorkflowName, registration.Version);
            return null;
        }

        if (run.WorkflowVersion < registration.MinimumVersion)
        {
            Log.WorkflowVersionNoLongerSupported(
                _logger,
                run.Id,
                run.WorkflowVersion,
                run.WorkflowName,
                registration.MinimumVersion,
                registration.Version);
            return null;
        }

        return registration;
    }

    private async Task ExecuteWorkflowAsync(
        WorkflowRun run,
        WorkflowLease lease,
        WorkflowRegistration registration,
        IReadOnlyList<JournalEntry> journal,
        RunCancellation cancellation,
        LeaseRenewal renewal,
        ExecutionTelemetry telemetry,
        CancellationToken cancellationToken)
    {
        var scope = _scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var context = new WorkflowContext(
                run,
                lease,
                journal,
                _store,
                _runFactory,
                _messageSignal,
                _timeProvider,
                _options,
                telemetry,
                _logger,
                cancellation,
                renewal.ExecutionToken);
            var execution = StartWorkflow(scope.ServiceProvider, registration, run.Input, context, renewal.ExecutionToken);
            await Task.WhenAny(execution, context.Halted).ConfigureAwait(false);

            // The final write clears the lease, so a renewal that ran during it would find the lease gone and cancel
            // a run that ended correctly.
            await renewal.StopAsync().ConfigureAwait(false);
            if (context.Halted.IsCompleted)
            {
                ObserveAbandoned(execution);
                await StopAsync(context, lease, renewal, telemetry, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await FinishAsync(run, lease, execution, renewal, telemetry, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private Task<string> StartWorkflow(
        IServiceProvider services,
        WorkflowRegistration registration,
        string input,
        WorkflowContext context,
        CancellationToken executionToken)
    {
        try
        {
            var workflow = (IWorkflowRunner)services.GetRequiredService(registration.WorkflowType);
            return RunWorkflowAsync(workflow, input, context, executionToken);
        }
        catch (Exception exception)
        {
            return Task.FromException<string>(exception);
        }
    }

    // An exception that leaves RunAsync fails or cancels the run for good, so the undo actions that have not run yet run
    // first. An exception thrown while the execution is canceled is an interruption: the run replays later, so nothing is
    // undone.
    private async Task<string> RunWorkflowAsync(
        IWorkflowRunner workflow,
        string input,
        WorkflowContext context,
        CancellationToken executionToken)
    {
        try
        {
            return await workflow.RunAsync(input, context, _options.JsonSerializerOptions).ConfigureAwait(false);
        }
        catch (Exception exception) when (context.UndoActions.HasPending && !executionToken.IsCancellationRequested)
        {
            if (exception is WorkflowCanceledException)
            {
                Log.CompensatingCanceledRun(_logger, context.WorkflowId);
            }
            else
            {
                Log.CompensatingFailedRun(_logger, context.WorkflowId);
            }

            await context.UndoActions.RunAsync(owner: null, cause: exception).ConfigureAwait(false);
            throw;
        }
    }

    private async Task StopAsync(
        WorkflowContext context,
        WorkflowLease lease,
        LeaseRenewal renewal,
        ExecutionTelemetry telemetry,
        CancellationToken cancellationToken)
    {
        if (context.ParkRequest is { } park)
        {
            await _store.ParkRunAsync(lease, park.WakeAt, park.Waits, park.WakeOnCancel, cancellationToken).ConfigureAwait(false);
            telemetry.Parked();
        }
        else
        {
            var interruption = ToInterruption(renewal, context.Interruption!);
            await HandleInterruptionAsync(lease.WorkflowId, lease, interruption, telemetry, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task FinishAsync(
        WorkflowRun run,
        WorkflowLease lease,
        Task<string> execution,
        LeaseRenewal renewal,
        ExecutionTelemetry telemetry,
        CancellationToken cancellationToken)
    {
        string result;
        try
        {
            result = await execution.ConfigureAwait(false);
        }
        catch (Exception exception) when (renewal.ExecutionToken.IsCancellationRequested)
        {
            var interruption = ToInterruption(renewal, exception);
            await HandleInterruptionAsync(run.Id, lease, interruption, telemetry, cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (WorkflowCanceledException exception)
        {
            Log.RunCanceled(_logger, run.Id, run.WorkflowName);
            var canceledAt = _timeProvider.GetUtcNowInMicroseconds();
            await _store
                .CancelRunAsync(lease, WorkflowError.FromException(exception), canceledAt, cancellationToken)
                .ConfigureAwait(false);
            telemetry.Canceled(canceledAt);
            return;
        }
        catch (Exception exception)
        {
            Log.RunFailed(_logger, exception, run.Id, run.WorkflowName);
            var failedAt = _timeProvider.GetUtcNowInMicroseconds();
            await _store
                .FailRunAsync(lease, WorkflowError.FromException(exception), failedAt, cancellationToken)
                .ConfigureAwait(false);
            telemetry.Failed(exception, failedAt);
            return;
        }

        var completedAt = _timeProvider.GetUtcNowInMicroseconds();
        await _store.CompleteRunAsync(lease, result, completedAt, cancellationToken).ConfigureAwait(false);
        telemetry.Completed(completedAt);
    }

    private async Task HandleInterruptionAsync(
        string workflowId,
        WorkflowLease lease,
        Exception interruption,
        ExecutionTelemetry telemetry,
        CancellationToken cancellationToken)
    {
        telemetry.Interrupted(interruption);
        if (interruption is LeaseLostException)
        {
            Log.LeaseLost(_logger, workflowId);
            return;
        }

        if (!cancellationToken.IsCancellationRequested)
        {
            Log.StoreFailed(_logger, interruption, workflowId);
        }

        await ReleaseAsync(lease).ConfigureAwait(false);
    }

    private async Task ReleaseAsync(WorkflowLease lease)
    {
        try
        {
            // The engine may be stopping, so the release must not depend on the canceled token: a released run
            // resumes on the next lease at once instead of after the lease expires.
            await _store.ReleaseLeaseAsync(lease, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Log.StoreFailed(_logger, exception, lease.WorkflowId);
        }
    }
}
