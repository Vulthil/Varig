using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Varig.Messaging;

namespace Varig.Runtime;

internal sealed class MessageRelay : BackgroundService
{
    // A full batch means more messages are probably due, so the relay looks again at once instead of waiting.
    private const int BatchSize = 100;

    private readonly WorkflowEngine _engine;
    private readonly VarigOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly IMessageTransport? _transport;
    private readonly MessageSignal _messageSignal;
    private readonly ILogger _logger;

    public MessageRelay(
        WorkflowEngine engine,
        VarigOptions options,
        TimeProvider timeProvider,
        IMessageTransport? transport,
        MessageSignal messageSignal,
        ILoggerFactory loggerFactory)
    {
        _engine = engine;
        _options = options;
        _timeProvider = timeProvider;
        _transport = transport;
        _messageSignal = messageSignal;
        _logger = loggerFactory.CreateLogger<MessageRelay>();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Without a transport the messages stay in the outbox, where an instance that has one sends them.
        if (!_options.WorkerEnabled || _transport is null)
        {
            return;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (await SendDueMessagesAsync(stoppingToken).ConfigureAwait(false) < BatchSize)
                {
                    await WaitForMessagesAsync(stoppingToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping. A message whose send stopped goes out again when its lease expires.
        }
    }

    private async Task<int> SendDueMessagesAsync(CancellationToken stoppingToken)
    {
        try
        {
            return await _engine.SendDueMessagesAsync(BatchSize, stoppingToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            Log.RelayFailed(_logger, exception, _options.PollingInterval);
            return 0;
        }
    }

    private async Task WaitForMessagesAsync(CancellationToken stoppingToken)
    {
        using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var pollingInterval = Task.Delay(_options.PollingInterval, _timeProvider, waitCancellation.Token);
        var signal = _messageSignal.WaitAsync(waitCancellation.Token);
        await Task.WhenAny(pollingInterval, signal).ConfigureAwait(false);
        await waitCancellation.CancelAsync().ConfigureAwait(false);
        stoppingToken.ThrowIfCancellationRequested();
    }
}
