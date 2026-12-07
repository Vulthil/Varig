using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Varig.Storage;

namespace Varig.Runtime;

internal sealed class WorkflowWorker : BackgroundService
{
    private readonly WorkflowEngine _engine;
    private readonly VarigOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly IDueRunSignal? _dueRunSignal;
    private readonly ILogger _logger;

    public WorkflowWorker(
        WorkflowEngine engine,
        VarigOptions options,
        TimeProvider timeProvider,
        IDueRunSignal? dueRunSignal,
        ILoggerFactory loggerFactory)
    {
        _engine = engine;
        _options = options;
        _timeProvider = timeProvider;
        _dueRunSignal = dueRunSignal;
        _logger = loggerFactory.CreateLogger<WorkflowWorker>();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.WorkerEnabled)
        {
            return;
        }

        using var slots = new SemaphoreSlim(_options.MaxConcurrentRuns, _options.MaxConcurrentRuns);
        await ExecuteDueRunsUntilStoppedAsync(slots, stoppingToken).ConfigureAwait(false);
    }

    private static int TakeFreeSlots(SemaphoreSlim slots)
    {
        var taken = 0;
        while (slots.Wait(0))
        {
            taken++;
        }

        return taken;
    }

    private async Task ExecuteDueRunsUntilStoppedAsync(SemaphoreSlim slots, CancellationToken stoppingToken)
    {
        var executions = new List<Task>();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // The worker leases only as many runs as it has free slots, so a leased run never waits for a slot
                // while its lease runs out.
                await slots.WaitAsync(stoppingToken).ConfigureAwait(false);
                var freeSlots = 1 + TakeFreeSlots(slots);
                var runs = await AcquireAsync(freeSlots, stoppingToken).ConfigureAwait(false);
                if (runs.Count < freeSlots)
                {
                    slots.Release(freeSlots - runs.Count);
                }

                executions.RemoveAll(static execution => execution.IsCompleted);
                executions.AddRange(runs.Select(run => Task.Run(() => ExecuteAsync(run, slots, stoppingToken), CancellationToken.None)));
                if (runs.Count < freeSlots)
                {
                    await WaitForDueRunsAsync(stoppingToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping. The executions see the same token and give up their leases.
        }

        await Task.WhenAll(executions).ConfigureAwait(false);
    }

    private async Task WaitForDueRunsAsync(CancellationToken stoppingToken)
    {
        if (_dueRunSignal is null)
        {
            await Task.Delay(_options.PollingInterval, _timeProvider, stoppingToken).ConfigureAwait(false);
            return;
        }

        using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var pollingInterval = Task.Delay(_options.PollingInterval, _timeProvider, waitCancellation.Token);
        var signal = WaitForSignalAsync(_dueRunSignal, waitCancellation.Token);
        await Task.WhenAny(pollingInterval, signal).ConfigureAwait(false);
        await waitCancellation.CancelAsync().ConfigureAwait(false);
        stoppingToken.ThrowIfCancellationRequested();
    }

    private async Task WaitForSignalAsync(IDueRunSignal dueRunSignal, CancellationToken cancellationToken)
    {
        try
        {
            await dueRunSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // A signal that fails at once would make the worker query the store in a tight loop, so this wait lasts
            // until the polling interval ends instead.
            Log.DueRunSignalFailed(_logger, exception, _options.PollingInterval);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<WorkflowRun>> AcquireAsync(int maxCount, CancellationToken stoppingToken)
    {
        try
        {
            return await _engine.AcquireDueRunsAsync(maxCount, stoppingToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            Log.PickupFailed(_logger, exception, _options.PollingInterval);
            return [];
        }
    }

    private async Task ExecuteAsync(WorkflowRun run, SemaphoreSlim slots, CancellationToken stoppingToken)
    {
        try
        {
            await _engine.ExecuteLeasedRunAsync(run, stoppingToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // One run's failure must not stop the worker from executing the others.
            Log.ExecutionFailed(_logger, exception, run.Id);
        }
        finally
        {
            slots.Release();
        }
    }
}
