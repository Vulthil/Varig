using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Varig.Storage;

namespace Varig.Runtime;

internal sealed class RunRetention : BackgroundService
{
    // Small batches keep each delete a short transaction, so a large backlog never holds locks that runs wait for.
    private const int BatchSize = 1000;

    private readonly IWorkflowStore _store;
    private readonly VarigOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    public RunRetention(IWorkflowStore store, VarigOptions options, TimeProvider timeProvider, ILoggerFactory loggerFactory)
    {
        _store = store;
        _options = options;
        _timeProvider = timeProvider;
        _logger = loggerFactory.CreateLogger<RunRetention>();
    }

    public static TimeSpan CleanupInterval { get; } = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.WorkerEnabled || _options.FinishedRunRetention is not { } retention)
        {
            return;
        }

        try
        {
            while (true)
            {
                await Task.Delay(CleanupInterval, _timeProvider, stoppingToken).ConfigureAwait(false);
                await DeleteExpiredAsync(retention, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping. The next start deletes what this pass left.
        }
    }

    private async Task DeleteExpiredAsync(TimeSpan retention, CancellationToken stoppingToken)
    {
        try
        {
            var before = _timeProvider.GetUtcNowInMicroseconds() - retention;
            var runs = await DeleteInBatchesAsync(
                    maxCount => _store.DeleteFinishedRunsAsync(before, maxCount, stoppingToken))
                .ConfigureAwait(false);

            // An event published before the retention period started is kept while an unfinished run that was created
            // before it may still wait for it, so the store decides which of the old events are safe to delete.
            var events = await DeleteInBatchesAsync(
                    maxCount => _store.DeleteEventsAsync(before, maxCount, stoppingToken))
                .ConfigureAwait(false);
            if (runs + events > 0)
            {
                Log.RetentionDeleted(_logger, runs, events);
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            Log.RetentionFailed(_logger, exception, CleanupInterval);
        }
    }

    private static async Task<int> DeleteInBatchesAsync(Func<int, Task<int>> deleteBatch)
    {
        var total = 0;
        int deleted;
        do
        {
            deleted = await deleteBatch(BatchSize).ConfigureAwait(false);
            total += deleted;
        }
        while (deleted == BatchSize);

        return total;
    }
}
