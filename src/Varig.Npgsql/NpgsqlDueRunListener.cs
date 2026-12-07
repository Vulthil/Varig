using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Npgsql;
using Varig.Storage;

namespace Varig.Npgsql;

internal sealed class NpgsqlDueRunListener : IDueRunSignal, IAsyncDisposable, IDisposable
{
    public static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private const string ListenCommand = $"LISTEN {NpgsqlDueRunChannel.Name}";
    private const string KeepAliveCommand = "SELECT 1";

    // A connection can die without a word from the server, for example behind a load balancer that drops idle
    // connections. The listener finds that out only when it writes to the connection, so it writes when it has heard
    // nothing for this long.
    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(30);

    private readonly Func<NpgsqlConnection> _createConnection;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly Channel<bool> _signals = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    private readonly CancellationTokenSource _stopping = new();
    private Task? _listening;

    public NpgsqlDueRunListener(Func<NpgsqlConnection> createConnection, TimeProvider timeProvider, ILoggerFactory loggerFactory)
    {
        _createConnection = createConnection;
        _timeProvider = timeProvider;
        _logger = loggerFactory.CreateLogger<NpgsqlDueRunListener>();
    }

    public Task WaitAsync(CancellationToken cancellationToken)
    {
        // Only the worker waits, so only a process that executes runs holds a listening connection.
        _listening ??= Task.Run(() => ListenUntilStoppedAsync(_stopping.Token), CancellationToken.None);
        return _signals.Reader.ReadAsync(cancellationToken).AsTask();
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        if (_listening is not null)
        {
            await _listening.ConfigureAwait(false);
        }

        _stopping.Dispose();
    }

    public void Dispose()
    {
        _stopping.Cancel();

        // The listener stops at once when it is canceled, and it must close its connection before the services that
        // created it are gone.
        _listening?.GetAwaiter().GetResult();
        _stopping.Dispose();
    }

    private void Signal() => _signals.Writer.TryWrite(true);

    private async Task ListenUntilStoppedAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ListenAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    Log.ListenerFailed(_logger, exception, ReconnectDelay);
                }

                await Task.Delay(ReconnectDelay, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // The listener is stopping. A canceled wait can break the connection, so any exception can end it.
        }
    }

    private async Task ListenAsync(CancellationToken stoppingToken)
    {
        var connection = await OpenConnectionAsync(stoppingToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            connection.Notification += (_, _) => Signal();
            var listen = new NpgsqlCommand(ListenCommand, connection);
            await using (listen.ConfigureAwait(false))
            {
                await listen.ExecuteNonQueryAsync(stoppingToken).ConfigureAwait(false);
            }

            // A notification that was sent before the listener listened reached no one, so the worker looks for due
            // runs once now.
            Signal();
            while (!stoppingToken.IsCancellationRequested)
            {
                if (!await connection.WaitAsync(KeepAliveInterval, stoppingToken).ConfigureAwait(false))
                {
                    var keepAlive = new NpgsqlCommand(KeepAliveCommand, connection);
                    await using (keepAlive.ConfigureAwait(false))
                    {
                        await keepAlive.ExecuteNonQueryAsync(stoppingToken).ConfigureAwait(false);
                    }
                }
            }
        }
    }

    private async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken stoppingToken)
    {
        var connection = _createConnection();
        try
        {
            await connection.OpenAsync(stoppingToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
