using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Varig.Storage;
using Varig.Testing;

namespace Varig.Shared;

public abstract class RelationalEngineTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AReplayReadsTheSameNowAsTheFirstExecutionWhenTheClockIsFinerThanAMicrosecond()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync();
        await using var host = WorkflowTestHost.Create(
            varig => UseStore<TestDbContext>(varig.AddWorkflow<ClockWorkflow>()),
            services => services
                .AddDbContext<TestDbContext>(options => UseDatabase(options, connectionString))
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
    public async Task ARunThatWaitsForAnyOfSeveralEventsTakesTheOneThatArrives()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync();
        await using var host = WorkflowTestHost.Create(
            varig => UseStore<TestDbContext>(varig.AddWorkflow<PaymentWorkflow>()),
            services => services.AddDbContext<TestDbContext>(options => UseDatabase(options, connectionString)));
        await host.StartAsync<PaymentWorkflow>("payment-1", "order-1", _cancellationToken);

        // Act
        await host.PublishEventAsync("order-1", new PaymentRefused("no money"), _cancellationToken);
        await host.AdvanceTimeAsync(PaymentWorkflow.SettleTime, _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("payment-1", _cancellationToken)).ShouldBe("refused: no money");
    }

    [Fact]
    public async Task TwoFirstEventsThatArriveOnTwoInstancesAtTheSameTimeStartOneRun()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync();
        await using var first = CreateFulfilmentHost(connectionString);
        await using var second = CreateFulfilmentHost(connectionString);
        string[] orderIds = [.. Enumerable.Range(1, 20).Select(number => $"order-{number}")];

        // Act
        foreach (var orderId in orderIds)
        {
            await Task.WhenAll(
                first.Client.ReceiveEventAsync(new OrderConfirmed(orderId), $"confirmed-{orderId}", _cancellationToken),
                second.Client.ReceiveEventAsync(new OrderPaid(orderId, 25), $"paid-{orderId}", _cancellationToken));
        }

        await first.RunUntilIdleAsync(_cancellationToken);

        // Assert
        foreach (var orderId in orderIds)
        {
            (await first.GetResultAsync<string>(orderId, _cancellationToken)).ShouldBe($"{orderId} paid 25 after 2 events");
        }
    }

    [Fact]
    public async Task AContextThatDoesNotMapVarigsTablesIsRejectedWithAHint()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync();
        var services = new ServiceCollection();
        services.AddDbContext<PlainDbContext>(options => UseDatabase(options, connectionString));
        services.AddVarig(UseStore<PlainDbContext>);
        await using var provider = services.BuildServiceProvider();

        // Act
        var act = () => provider.GetRequiredService<IWorkflowStore>().GetRunAsync("run-1", _cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<InvalidOperationException>()).Message.ShouldContain("modelBuilder.ApplyVarig()");
    }

    protected abstract Task<string> CreateDatabaseAsync();

    protected abstract void UseDatabase(DbContextOptionsBuilder options, string connectionString);

    protected abstract void UseStore<TDbContext>(VarigBuilder varig)
        where TDbContext : DbContext;

    private WorkflowTestHost CreateFulfilmentHost(string connectionString) => WorkflowTestHost.Create(
        varig => UseStore<TestDbContext>(FulfilmentWorkflow.Register(varig)),
        services => services.AddDbContext<TestDbContext>(options => UseDatabase(options, connectionString)));
}
