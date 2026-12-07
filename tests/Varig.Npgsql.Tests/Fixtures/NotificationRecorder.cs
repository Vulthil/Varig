using Npgsql;
using Varig.Shared;

namespace Varig.Npgsql.Tests.Fixtures;

internal sealed class NotificationRecorder : IAsyncDisposable
{
    private const string EndPayload = "end-of-recording";
    private const string ListenCommand = $"LISTEN {NpgsqlDueRunChannel.Name}";
    private const string EndCommand = $"NOTIFY {NpgsqlDueRunChannel.Name}, '{EndPayload}'";

    private readonly NpgsqlConnection _connection;
    private readonly List<string> _payloads = [];

    private NotificationRecorder(NpgsqlConnection connection)
    {
        _connection = connection;
        _connection.Notification += (_, notification) => _payloads.Add(notification.Payload);
    }

    public static async Task<NotificationRecorder> StartAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var recorder = new NotificationRecorder(connection);
        await using var listen = new NpgsqlCommand(ListenCommand, connection);
        await listen.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return recorder;
    }

    // PostgreSQL delivers notifications in the order their transactions committed. Once the recorder's own last
    // notification arrives, every notification of a write that committed before it has arrived too.
    public async Task<IReadOnlyList<string>> StopAsync()
    {
        await using var end = new NpgsqlCommand(EndCommand, _connection);
        await end.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        while (!_payloads.Contains(EndPayload))
        {
            await _connection.WaitAsync(TestContext.Current.CancellationToken).WithinHangGuard();
        }

        return [.. _payloads.Where(payload => payload != EndPayload)];
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
