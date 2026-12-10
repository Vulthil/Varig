using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Varig.Npgsql.Tests.Fixtures;
using Varig.Shared;
using Varig.Storage;

namespace Varig.Npgsql.Tests;

public sealed class StoredFormatTests(PostgresServer server)
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARunStoredWithoutAWorkflowVersionReadsAsVersion1()
    {
        // Arrange
        await using var services = StoreServices.Create(await server.CreateDatabaseAsync(), StorePickup.EntityFrameworkCore);
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.ExecuteSqlRawAsync(
            """
            INSERT INTO varig_workflow_runs ("Id", "WorkflowName", "Input", "Status", "CreatedAt", "WakeAt")
            VALUES ('run-1', 'Workflow', '"input"', 'Pending', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z')
            """,
            _cancellationToken);

        // Act
        var run = await services.GetRequiredService<IWorkflowStore>().GetRunAsync("run-1", _cancellationToken);

        // Assert
        run.ShouldNotBeNull().WorkflowVersion.ShouldBe(1);
    }
}
