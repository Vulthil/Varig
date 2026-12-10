using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Varig.Npgsql.Tests.Fixtures;
using Varig.Shared;
using Varig.Storage;

namespace Varig.Npgsql.Tests;

public sealed class ConcurrencyTests(PostgresServer server) : RelationalStoreConcurrencyTests
{
    [Fact]
    public async Task APickupSkipsARunThatAnotherTransactionLocks()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        await using var services = CreateServices(connectionString, StorePickup.RowLocking);
        var store = services.GetRequiredService<IWorkflowStore>();
        await store.CreateRunAsync(NewRun("run-locked") with { WakeAt = Start.AddSeconds(-1) }, CancellationToken);
        await store.CreateRunAsync(NewRun("run-free"), CancellationToken);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(CancellationToken);
        await using var lockCommand = new NpgsqlCommand(
            """SELECT 1 FROM varig_workflow_runs WHERE "Id" = 'run-locked' FOR UPDATE""",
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

    protected override Task<string> CreateDatabaseAsync() => server.CreateDatabaseAsync();

    protected override IServiceCollection AddStore(
        IServiceCollection services,
        string connectionString,
        StorePickup pickup,
        Action<VarigBuilder>? configureVarig) =>
        services.AddPostgresStore(connectionString, pickup, configureVarig);
}
