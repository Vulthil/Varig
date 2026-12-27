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

    [Fact]
    public async Task ARunStoredWithoutANumberFindsAnEventFromASlowerClock()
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
        var store = services.GetRequiredService<IWorkflowStore>();
        var workflowEvent = new WorkflowEvent
        {
            Id = Guid.CreateVersion7(),
            EventName = "Confirmed",
            CorrelationKey = "key-1",
            Payload = "{}",
            PublishedAt = new DateTimeOffset(2025, 12, 31, 23, 59, 59, TimeSpan.Zero),
        };

        // Act
        await store.PublishEventAsync(workflowEvent, _cancellationToken);

        // Assert
        (await store.FindEventAsync("run-1", "Confirmed", "key-1", _cancellationToken)).ShouldBe(workflowEvent);
    }

    [Fact]
    public async Task AnEventFromASlowerClockThatWakesARunIsStoredWithTheTimeOfTheRun()
    {
        // Arrange
        var createdAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await using var services = StoreServices.Create(await server.CreateDatabaseAsync(), StorePickup.EntityFrameworkCore);
        var store = services.GetRequiredService<IWorkflowStore>();
        await store.CreateRunAsync(
            new WorkflowRun
            {
                Id = "run-1",
                WorkflowName = "Workflow",
                Input = "{}",
                Status = WorkflowStatus.Pending,
                CreatedAt = createdAt,
                WakeAt = createdAt,
            },
            _cancellationToken);
        var leased = await store.AcquireDueRunsAsync("instance-1", createdAt, TimeSpan.FromMinutes(1), maxCount: 1, _cancellationToken);
        var wait = new EventWait { Name = "wait", EventName = "Confirmed", CorrelationKey = "key-1" };
        await store.ParkRunAsync(leased.Single().Lease!, wakeAt: null, [wait], wakeOnCancel: true, _cancellationToken);
        var workflowEvent = new WorkflowEvent
        {
            Id = Guid.CreateVersion7(),
            EventName = "Confirmed",
            CorrelationKey = "key-1",
            Payload = "{}",
            PublishedAt = createdAt.AddSeconds(-1),
        };

        // Act
        await store.PublishEventAsync(workflowEvent, _cancellationToken);

        // Assert
        var found = await store.FindEventAsync("run-1", "Confirmed", "key-1", _cancellationToken);
        found.ShouldBe(workflowEvent with { PublishedAt = createdAt });
    }

    [Theory]
    [InlineData("2026-01-01T00:00:01Z", true)]
    [InlineData("2025-12-31T23:59:59Z", false)]
    public async Task AnEventStoredWithoutANumberMatchesARunByTheirTimes(string publishedAt, bool matches)
    {
        // Arrange
        await using var services = StoreServices.Create(await server.CreateDatabaseAsync(), StorePickup.EntityFrameworkCore);
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.ExecuteSqlRawAsync(
            """
            INSERT INTO varig_workflow_runs ("Id", "WorkflowName", "Input", "Status", "CreatedAt", "WakeAt")
            VALUES ('run-1', 'Workflow', '"input"', 'Pending', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
            INSERT INTO varig_events ("Id", "EventName", "CorrelationKey", "Payload", "PublishedAt")
            VALUES (gen_random_uuid(), 'Confirmed', 'key-1', '{{}}', {0}::timestamptz)
            """,
            [publishedAt],
            _cancellationToken);

        // Act
        var found = await services.GetRequiredService<IWorkflowStore>()
            .FindEventAsync("run-1", "Confirmed", "key-1", _cancellationToken);

        // Assert
        (found is not null).ShouldBe(matches);
    }
}
