using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Varig.EntityFrameworkCore;
using Varig.Npgsql.Tests.Fixtures;
using Varig.Shared;
using Varig.Storage;

namespace Varig.Npgsql.Tests;

public sealed class TransactionalStartTests(PostgresServer server)
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan PollingInterval = TimeSpan.FromHours(1);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARunAddedToTheApplicationsDbContextCommitsInTheSameSaveAsTheApplicationsData()
    {
        // Arrange
        await using var services = await CreateServicesForANewDatabaseAsync();
        await using var scope = services.CreateAsyncScope();
        var context = Context(scope);
        context.Orders.Add(new Order { Id = "order-1" });
        Starter(services).AddRun<ReportingWorkflow>(context, "order-1", "input");

        // Act
        await context.SaveChangesAsync(_cancellationToken);

        // Assert
        (await OrderExistsAsync(services, "order-1")).ShouldBeTrue();
        (await GetRunAsync(services, "order-1")).ShouldNotBeNull();
    }

    [Fact]
    public async Task AnAddedRunIsStoredAsStartAsyncStoresARun()
    {
        // Arrange
        await using var services = await CreateServicesForANewDatabaseAsync();
        await services.GetRequiredService<IWorkflowClient>().StartAsync<ReportingWorkflow>("started", "input", _cancellationToken);
        await using var scope = services.CreateAsyncScope();
        var context = Context(scope);
        Starter(services).AddRun<ReportingWorkflow>(context, "added", "input");

        // Act
        await context.SaveChangesAsync(_cancellationToken);

        // Assert
        var started = await GetRunAsync(services, "started");
        (await GetRunAsync(services, "added")).ShouldBe(started! with { Id = "added" });
    }

    [Fact]
    public async Task ASaveThatFailsStoresNoRun()
    {
        // Arrange
        await using var services = await CreateServicesForANewDatabaseAsync();
        await SaveOrderAsync(services, "order-1");
        await using var scope = services.CreateAsyncScope();
        var context = Context(scope);
        context.Orders.Add(new Order { Id = "order-1" });
        Starter(services).AddRun<ReportingWorkflow>(context, "order-1", "input");

        // Act
        var save = () => context.SaveChangesAsync(_cancellationToken);

        // Assert
        await save.ShouldThrowAsync<DbUpdateException>();
        (await GetRunAsync(services, "order-1")).ShouldBeNull();
    }

    [Fact]
    public async Task ARolledBackTransactionStoresNoRunAndWakesNoWorker()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        await using var services = CreateServices(connectionString);
        await using var recorder = await NotificationRecorder.StartAsync(connectionString);
        await using var scope = services.CreateAsyncScope();
        var context = Context(scope);
        await using var transaction = await context.Database.BeginTransactionAsync(_cancellationToken);
        context.Orders.Add(new Order { Id = "order-1" });
        Starter(services).AddRun<ReportingWorkflow>(context, "order-1", "input");
        await context.SaveChangesAsync(_cancellationToken);

        // Act
        await transaction.RollbackAsync(_cancellationToken);

        // Assert
        (await GetRunAsync(services, "order-1")).ShouldBeNull();
        (await OrderExistsAsync(services, "order-1")).ShouldBeFalse();
        (await recorder.StopAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task ARunAddedInAnExplicitTransactionCommitsAndWakesTheWorkersWhenTheApplicationCommits()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        await using var services = CreateServices(connectionString);
        await using var recorder = await NotificationRecorder.StartAsync(connectionString);
        await using var scope = services.CreateAsyncScope();
        var context = Context(scope);
        await using var transaction = await context.Database.BeginTransactionAsync(_cancellationToken);
        context.Orders.Add(new Order { Id = "order-1" });
        Starter(services).AddRun<ReportingWorkflow>(context, "order-1", "input");
        await context.SaveChangesAsync(_cancellationToken);
        var runBeforeTheCommit = await GetRunAsync(services, "order-1");

        // Act
        await transaction.CommitAsync(_cancellationToken);

        // Assert
        runBeforeTheCommit.ShouldBeNull();
        (await GetRunAsync(services, "order-1")).ShouldNotBeNull();
        (await OrderExistsAsync(services, "order-1")).ShouldBeTrue();
        (await recorder.StopAsync()).ShouldBe([string.Empty]);
    }

    [Fact]
    public async Task OnlyTheSaveThatAddsARunWakesTheWorkers()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        await using var services = CreateServices(connectionString);
        await using var recorder = await NotificationRecorder.StartAsync(connectionString);
        await using var scope = services.CreateAsyncScope();
        var context = Context(scope);
        Starter(services).AddRun<ReportingWorkflow>(context, "order-1", "input");
        await context.SaveChangesAsync(_cancellationToken);
        context.Orders.Add(new Order { Id = "order-1" });

        // Act
        await context.SaveChangesAsync(_cancellationToken);

        // Assert
        (await recorder.StopAsync()).ShouldBe([string.Empty]);
    }

    [Fact]
    public async Task AWorkerStartsAnAddedRunWithoutWaitingForThePollingInterval()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        var timeProvider = new ObservableTimeProvider(Start);
        var startedRuns = new StartedRuns();
        await using var workerInstance = new ServiceCollection()
            .AddSingleton<TimeProvider>(timeProvider)
            .AddSingleton(startedRuns)
            .AddPostgresStore(connectionString, StorePickup.RowLocking, varig =>
            {
                varig.AddWorkflow<ReportingWorkflow>();
                varig.PollingInterval = PollingInterval;
            })
            .BuildServiceProvider();
        await using var applicationInstance = CreateServices(connectionString, timeProvider);
        var worker = workerInstance.GetServices<IHostedService>().Single(service => service.GetType().Name == "WorkflowWorker");
        await worker.StartAsync(_cancellationToken);
        await WaitUntilTheWorkerListensAsync(timeProvider);
        await using var scope = applicationInstance.CreateAsyncScope();
        var context = Context(scope);
        context.Orders.Add(new Order { Id = "order-1" });
        Starter(applicationInstance).AddRun<ReportingWorkflow>(context, "order-1", "input");

        // Act
        await context.SaveChangesAsync(_cancellationToken);
        var started = await startedRuns.WaitForNextAsync(_cancellationToken);
        await worker.StopAsync(_cancellationToken);

        // Assert
        started.ShouldBe("order-1");
    }

    [Fact]
    public async Task AddingARunWithTheIdOfAStoredRunFailsTheWholeSave()
    {
        // Arrange
        await using var services = await CreateServicesForANewDatabaseAsync();
        await services.GetRequiredService<IWorkflowClient>().StartAsync<ReportingWorkflow>("order-1", "first", _cancellationToken);
        var storedRun = await GetRunAsync(services, "order-1");
        await using var scope = services.CreateAsyncScope();
        var context = Context(scope);
        context.Orders.Add(new Order { Id = "order-1" });
        Starter(services).AddRun<ReportingWorkflow>(context, "order-1", "second");

        // Act
        var save = () => context.SaveChangesAsync(_cancellationToken);

        // Assert
        await save.ShouldThrowAsync<DbUpdateException>();
        (await OrderExistsAsync(services, "order-1")).ShouldBeFalse();
        (await GetRunAsync(services, "order-1")).ShouldBe(storedRun);
    }

    [Fact]
    public async Task AddingARunToADbContextThatDoesNotMapVarigsTablesIsRejectedWithAHint()
    {
        // Arrange
        var connectionString = await server.CreateDatabaseAsync();
        await using var services = CreateServices(connectionString);
        await using var context = new PlainDbContext(
            new DbContextOptionsBuilder<PlainDbContext>().UseNpgsql(connectionString).Options);

        // Act
        var act = () => Starter(services).AddRun<ReportingWorkflow>(context, "order-1", "input");

        // Assert
        act.ShouldThrow<InvalidOperationException>().Message.ShouldContain("modelBuilder.ApplyVarig()");
    }

    private static TestDbContext Context(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<TestDbContext>();

    private static IDbContextWorkflowStarter Starter(IServiceProvider services) =>
        services.GetRequiredService<IDbContextWorkflowStarter>();

    private static ServiceProvider CreateServices(string connectionString, TimeProvider? timeProvider = null) =>
        new ServiceCollection()
            .AddSingleton(timeProvider ?? new FakeTimeProvider(Start))
            .AddPostgresStore(connectionString, StorePickup.RowLocking, varig =>
            {
                varig.AddWorkflow<ReportingWorkflow>();
                varig.WorkerEnabled = false;
            })
            .BuildServiceProvider();

    private async Task<ServiceProvider> CreateServicesForANewDatabaseAsync() => CreateServices(await server.CreateDatabaseAsync());

    private Task<WorkflowRun?> GetRunAsync(IServiceProvider services, string workflowId) =>
        services.GetRequiredService<IWorkflowClient>().GetRunAsync(workflowId, _cancellationToken);

    private async Task<bool> OrderExistsAsync(IServiceProvider services, string orderId)
    {
        await using var scope = services.CreateAsyncScope();
        return await Context(scope).Orders.AnyAsync(order => order.Id == orderId, _cancellationToken);
    }

    private async Task SaveOrderAsync(IServiceProvider services, string orderId)
    {
        await using var scope = services.CreateAsyncScope();
        var context = Context(scope);
        context.Orders.Add(new Order { Id = orderId });
        await context.SaveChangesAsync(_cancellationToken);
    }

    private async Task WaitUntilTheWorkerListensAsync(ObservableTimeProvider timeProvider)
    {
        // The worker finds no run and waits, which starts its listener. The listener signals once when it listens, so
        // the worker looks again, finds no run, and waits a second time.
        await timeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);
        await timeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);
    }
}
