using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;

namespace Varig.RabbitMq;

internal sealed class RabbitMqConnection(RabbitMqOptions options, IServiceProvider services) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _ownedConnection;

    public async Task<IConnection> GetAsync(CancellationToken cancellationToken)
    {
        if (options.ConnectionString is not { } connectionString)
        {
            // Resolved here, not in the constructor, because a registered connection may connect when it is resolved,
            // and a broker that is down must not stop the host from starting.
            return services.GetService<IConnection>() ?? throw new InvalidOperationException(
                "Varig has no RabbitMQ connection. Set ConnectionString in UseRabbitMq, or register an IConnection, for example with Aspire's AddRabbitMQClient.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // The client recovers a connection that it opened once, so only a connection that never opened is opened
            // again here.
            return _ownedConnection ??= await new ConnectionFactory
            {
                Uri = new Uri(connectionString),
                ClientProvidedName = "Varig",
            }.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_ownedConnection is { } connection)
        {
            await connection.CloseAsync().ConfigureAwait(false);
            await connection.DisposeAsync().ConfigureAwait(false);
        }

        _gate.Dispose();
    }
}
