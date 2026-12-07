using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Varig.Runtime;
using Varig.Storage;

namespace Varig;

/// <summary>
/// Executes workflow runs that are due: it leases them from the <see cref="IWorkflowStore"/>, replays each one, and
/// stores where it ends: completed, failed, or parked until a timer or an event wakes it.
/// </summary>
/// <remarks>
/// <para>
/// A host calls <see cref="ExecuteDueRunsAsync"/> whenever it wants to make progress, for example in a loop or from a
/// scheduled function. Instances that share a store can call it at the same time: the lease gives each run to one
/// instance at a time.
/// </para>
/// <para>
/// A store failure never fails a run. The engine stops the execution, gives up the lease, and the run resumes from its
/// journal the next time an instance leases it.
/// </para>
/// </remarks>
public sealed class WorkflowEngine
{
    // Another instance of a rolling deploy may know the workflow, so the run waits instead of failing. Parking it for a
    // while keeps this instance from leasing it again in a tight loop.
    private static readonly TimeSpan UnregisteredWorkflowDelay = TimeSpan.FromMinutes(1);

    private readonly IWorkflowStore _store;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly VarigOptions _options;
    private readonly ILogger _logger;

    internal WorkflowEngine(
        IWorkflowStore store,
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        VarigOptions options,
        ILoggerFactory loggerFactory)
    {
        _store = store;
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _options = options;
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
        var now = _timeProvider.GetUtcNowInMicroseconds();
        var runs = await _store
            .AcquireDueRunsAsync(_options.Owner, now, _options.LeaseDuration, maxCount, cancellationToken)
            .ConfigureAwait(false);

        foreach (var run in runs)
        {
            var lease = run.Lease ?? throw new InvalidOperationException(
                $"The store returned workflow run '{run.Id}' without a lease.");
            if (cancellationToken.IsCancellationRequested)
            {
                await ReleaseAsync(lease).ConfigureAwait(false);
                continue;
            }

            await ExecuteAsync(run, lease, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return runs.Count;
    }

    private static void ObserveAbandoned(Task task) =>
        _ = task.ContinueWith(
            static abandoned => _ = abandoned.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private async Task ExecuteAsync(WorkflowRun run, WorkflowLease lease, CancellationToken cancellationToken)
    {
        try
        {
            if (!_options.TryGetWorkflow(run.WorkflowName, out var registration))
            {
                Log.WorkflowNotRegistered(_logger, run.Id, run.WorkflowName);
                await _store
                    .ParkRunAsync(lease, _timeProvider.GetUtcNowInMicroseconds() + UnregisteredWorkflowDelay, [], cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            var journal = await _store.GetJournalAsync(run.Id, cancellationToken).ConfigureAwait(false);
            var scope = _scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var context = new WorkflowContext(
                    run,
                    lease,
                    journal,
                    _store,
                    _timeProvider,
                    _options,
                    _logger,
                    cancellationToken);
                var execution = StartWorkflow(scope.ServiceProvider, registration, run.Input, context);
                await Task.WhenAny(execution, context.Halted).ConfigureAwait(false);
                if (context.Halted.IsCompleted)
                {
                    ObserveAbandoned(execution);
                    await StopAsync(context, lease, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await FinishAsync(run, lease, execution, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception)
        {
            await HandleInterruptionAsync(run.Id, lease, exception, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<string> StartWorkflow(
        IServiceProvider services,
        WorkflowRegistration registration,
        string input,
        WorkflowContext context)
    {
        try
        {
            var workflow = (IWorkflowRunner)services.GetRequiredService(registration.WorkflowType);
            return workflow.RunAsync(input, context, _options.JsonSerializerOptions);
        }
        catch (Exception exception)
        {
            return Task.FromException<string>(exception);
        }
    }

    private async Task StopAsync(WorkflowContext context, WorkflowLease lease, CancellationToken cancellationToken)
    {
        if (context.ParkRequest is { } park)
        {
            await _store.ParkRunAsync(lease, park.WakeAt, park.Waits, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await HandleInterruptionAsync(lease.WorkflowId, lease, context.Interruption!, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task FinishAsync(
        WorkflowRun run,
        WorkflowLease lease,
        Task<string> execution,
        CancellationToken cancellationToken)
    {
        string result;
        try
        {
            result = await execution.ConfigureAwait(false);
        }
        catch (Exception exception) when (cancellationToken.IsCancellationRequested)
        {
            await HandleInterruptionAsync(run.Id, lease, exception, cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (Exception exception)
        {
            Log.RunFailed(_logger, exception, run.Id, run.WorkflowName);
            await _store
                .FailRunAsync(lease, WorkflowError.FromException(exception), _timeProvider.GetUtcNowInMicroseconds(), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await _store.CompleteRunAsync(lease, result, _timeProvider.GetUtcNowInMicroseconds(), cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleInterruptionAsync(
        string workflowId,
        WorkflowLease lease,
        Exception interruption,
        CancellationToken cancellationToken)
    {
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
