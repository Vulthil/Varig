using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Varig.Npgsql.Tests.Fixtures;
using Varig.Storage;
using Varig.Testing;

namespace Varig.Npgsql.Tests;

public sealed class EngineTests(PostgresServer server)
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AReplayReadsTheSameNowAsTheFirstExecutionWhenTheClockIsFinerThanAMicrosecond()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        await using var host = WorkflowTestHost.Create(
            varig => varig.AddWorkflow<ClockWorkflow>().UseNpgsql<TestDbContext>(),
            services => services
                .AddDbContext<TestDbContext>(options => options.UseNpgsql(connectionString))
                .AddSingleton<NowLog>());
        host.TimeProvider.SetUtcNow(Start.AddTicks(7));
        await host.StartAsync<ClockWorkflow>("clock-1", "input", _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromHours(1), _cancellationToken);

        // Assert
        var values = host.Services.GetRequiredService<NowLog>().Values;
        values.ShouldBe([Start, Start, Start, Start, Start.AddHours(1)]);
        (await host.GetRunAsync("clock-1", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Completed);
    }

    [Fact]
    public async Task AContextThatDoesNotMapVarigsTablesIsRejectedWithAHint()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        var services = new ServiceCollection();
        services.AddDbContext<PlainDbContext>(options => options.UseNpgsql(connectionString));
        services.AddVarig(varig => varig.UseNpgsql<PlainDbContext>());
        await using var provider = services.BuildServiceProvider();

        // Act
        var act = () => provider.GetRequiredService<IWorkflowStore>().GetRunAsync("run-1", _cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<InvalidOperationException>()).Message.ShouldContain("modelBuilder.ApplyVarig()");
    }
}
