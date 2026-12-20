using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Varig.Shared;
using Varig.SqlServer.Tests.Fixtures;
using Varig.Storage;

namespace Varig.SqlServer.Tests;

public sealed class ConcurrencyTests(SqlServerContainer server) : RelationalStoreConcurrencyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APickupSkipsARunThatAnotherTransactionLocks(bool readCommittedSnapshot)
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync(readCommittedSnapshot);
        await using var services = CreateServices(connectionString, StorePickup.RowLocking);
        var store = services.GetRequiredService<IWorkflowStore>();
        await store.CreateRunAsync(NewRun("run-locked") with { WakeAt = Start.AddSeconds(-1) }, CancellationToken);
        await store.CreateRunAsync(NewRun("run-free"), CancellationToken);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(CancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(CancellationToken);
        await using var lockCommand = new SqlCommand(
            "SELECT 1 FROM varig_workflow_runs WITH (UPDLOCK, ROWLOCK) WHERE Id = 'run-locked'",
            connection,
            transaction);
        await lockCommand.ExecuteNonQueryAsync(CancellationToken);

        // Act
        var leased = await store
            .AcquireDueRunsAsync("instance-1", Start, LeaseDuration, maxCount: 10, CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), CancellationToken);

        // Assert
        leased.ShouldHaveSingleItem().Id.ShouldBe("run-free");
    }

    [Fact]
    public async Task APublishThatSqlServerEndsAsADeadlockVictimRunsAgain()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        await using var services = CreateServices(connectionString, StorePickup.RowLocking);
        var store = services.GetRequiredService<IWorkflowStore>();
        await store.CreateRunAsync(NewRun("run-1"), CancellationToken);
        var lease = (await store.AcquireDueRunsAsync("instance-1", Start, LeaseDuration, maxCount: 1, CancellationToken))
            .Single().Lease!;
        await store.ParkRunAsync(lease, wakeAt: null, [new EventWait
        {
            Name = "wait",
            EventName = "Confirmed",
            CorrelationKey = "key-1",
        }], wakeOnCancel: true, CancellationToken);
        var workflowEvent = new WorkflowEvent
        {
            Id = Guid.NewGuid(),
            EventName = "Confirmed",
            CorrelationKey = "key-1",
            Payload = "{}",
            PublishedAt = Start.AddSeconds(1),
        };
        await using var blocker = new SqlConnection(connectionString);
        await blocker.OpenAsync(CancellationToken);
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync(CancellationToken);
        await ExecuteAsync(
            blocker,
            transaction,
            "SET DEADLOCK_PRIORITY HIGH; UPDATE varig_workflow_runs SET WakeAt = WakeAt WHERE Id = 'run-1'");

        // Act
        var publish = store.PublishEventAsync(workflowEvent, CancellationToken);
        await WaitUntilStoredAsync(connectionString, workflowEvent.Id).WithinHangGuard();
        await ExecuteAsync(blocker, transaction, "SELECT COUNT(*) FROM varig_events WHERE Id = @id", workflowEvent.Id);
        await transaction.CommitAsync(CancellationToken);
        var woken = await publish.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken);

        // Assert
        woken.ShouldBe(1);
    }

    protected override Task<string> CreateDatabaseAsync() => server.CreateDatabaseAsync();

    protected override IServiceCollection AddStore(
        IServiceCollection services,
        string connectionString,
        StorePickup pickup,
        Action<VarigBuilder>? configureVarig) =>
        services.AddSqlServerStore(connectionString, pickup, configureVarig);

    private async Task ExecuteAsync(SqlConnection connection, SqlTransaction transaction, string sql, Guid? eventId = null)
    {
#pragma warning disable CA2100 // The statements are constants of this class; the event id is a parameter.
        await using var command = new SqlCommand(sql, connection, transaction);
#pragma warning restore CA2100

        // A command with parameters runs in sp_executesql, and a SET there ends with the command.
        if (eventId is { } id)
        {
            command.Parameters.AddWithValue("@id", id);
        }

        await command.ExecuteScalarAsync(CancellationToken);
    }

    private async Task WaitUntilStoredAsync(string connectionString, Guid eventId)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(CancellationToken);
        await using var command = new SqlCommand("SELECT COUNT(*) FROM varig_events WITH (NOLOCK) WHERE Id = @id", connection);
        command.Parameters.AddWithValue("@id", eventId);
        while (await command.ExecuteScalarAsync(CancellationToken) is 0)
        {
            CancellationToken.ThrowIfCancellationRequested();
        }
    }
}
