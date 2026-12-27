using Microsoft.Extensions.DependencyInjection;
using Varig.Shared;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class AnyEventWaitTests
{
    private const string Payment = "Payment";

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AWaitForAnyOfSeveralEventsParksTheRunUntilItsTimeout()
    {
        // Arrange
        await using var host = CreateHost();
        var startedAt = host.TimeProvider.GetUtcNow();

        // Act
        var run = await host.StartAsync<PaymentWorkflow>("payment-1", "order-1", _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Parked);
        run.WakeAt.ShouldBe(startedAt + PaymentWorkflow.Timeout);
    }

    [Fact]
    public async Task TheRunGetsTheEventThatArrivesAsItsOwnType()
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<PaymentWorkflow>("payment-1", "order-1", _cancellationToken);
        await host.StartAsync<PaymentWorkflow>("payment-2", "order-2", _cancellationToken);

        // Act
        var wokenByReceived = await host.PublishEventAsync("order-1", new PaymentReceived(25), _cancellationToken);
        var wokenByRefused = await host.PublishEventAsync("order-2", new PaymentRefused("no money"), _cancellationToken);
        await host.AdvanceTimeAsync(PaymentWorkflow.SettleTime, _cancellationToken);

        // Assert
        wokenByReceived.ShouldBe(1);
        wokenByRefused.ShouldBe(1);
        (await host.GetResultAsync<string>("payment-1", _cancellationToken)).ShouldBe("paid 25");
        (await host.GetResultAsync<string>("payment-2", _cancellationToken)).ShouldBe("refused: no money");
    }

    [Fact]
    public async Task AWaitForAnyOfSeveralEventsReturnsNullAfterItsTimeout()
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<PaymentWorkflow>("payment-1", "order-1", _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(PaymentWorkflow.Timeout, _cancellationToken);
        await host.AdvanceTimeAsync(PaymentWorkflow.SettleTime, _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("payment-1", _cancellationToken)).ShouldBe("timed out");
    }

    [Fact]
    public async Task TheRunTakesStoredEventsInTheOrderTheyWerePublished()
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<OrderAndPaymentWorkflow>("order-1", "order-1", _cancellationToken);
        await host.PublishEventAsync("order-1", new PaymentReceived(25), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);
        await host.PublishEventAsync("order-1", new OrderPlaced("book"), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(OrderAndPaymentWorkflow.DelayBeforeWaits, _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("order-1", _cancellationToken)).ShouldBe("paid 25, placed book");
    }

    [Fact]
    public async Task ALaterWaitDoesNotTakeAnEventThatAnEarlierWaitTook()
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<OrderAndPaymentWorkflow>("order-1", "order-1", _cancellationToken);
        await host.AdvanceTimeAsync(OrderAndPaymentWorkflow.DelayBeforeWaits, _cancellationToken);
        await host.PublishEventAsync("order-1", new OrderPlaced("book"), _cancellationToken);

        // Act
        var waiting = await host.GetRunAsync("order-1", _cancellationToken);
        await host.PublishEventAsync("order-1", new PaymentReceived(25), _cancellationToken);

        // Assert
        waiting.Status.ShouldBe(WorkflowStatus.Parked);
        (await host.GetResultAsync<string>("order-1", _cancellationToken)).ShouldBe("placed book, paid 25");
    }

    [Theory]
    [InlineData("card-1")]
    [InlineData("cash-1")]
    public async Task AWaitCanExpectOneTypeWithSeveralCorrelationKeys(string correlationKey)
    {
        // Arrange
        await using var host = CreateHost(ExpectedEvent.Of<PaymentReceived>("card-1"), ExpectedEvent.Of<PaymentReceived>("cash-1"));
        await host.StartAsync<ExpectedEventsWorkflow>("any-1", "input", _cancellationToken);

        // Act
        await host.PublishEventAsync(correlationKey, new PaymentReceived(25), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("any-1", _cancellationToken)).ShouldBe(new PaymentReceived(25).ToString());
    }

    [Theory]
    [InlineData(CrashPoint.BeforeSave)]
    [InlineData(CrashPoint.AfterSave)]
    public async Task ACrashAtTheWaitGivesTheRunTheSameEvent(CrashPoint crashPoint)
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<PaymentWorkflow>("payment-1", "order-1", _cancellationToken);
        host.SimulateCrash("payment", crashPoint);

        // Act
        await host.PublishEventAsync("order-1", new PaymentRefused("no money"), _cancellationToken);
        await host.PublishEventAsync("order-1", new PaymentReceived(25), _cancellationToken);
        await host.AdvanceTimeAsync(PaymentWorkflow.SettleTime, _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("payment-1", _cancellationToken)).ShouldBe("refused: no money");
    }

    [Fact]
    public async Task ACancelEndsAWaitForAnyOfSeveralEvents()
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<PaymentWorkflow>("payment-1", "order-1", _cancellationToken);

        // Act
        await host.CancelAsync("payment-1", "The customer left.", _cancellationToken);

        // Assert
        (await host.GetRunAsync("payment-1", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Canceled);
    }

    [Fact]
    public async Task TheJournalFormatOfANamedEventNeverChangesBetweenVersionsOfVarig()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig
            .AddWorkflow<PaymentWorkflow>()
            .AddEvent<PaymentRefused>("payment-refused"));
        await host.StartAsync<PaymentWorkflow>("payment-1", "order-1", _cancellationToken);

        // Act
        await host.PublishEventAsync("order-1", new PaymentRefused("no money"), _cancellationToken);

        // Assert
        var entry = (await host.GetJournalAsync("payment-1", _cancellationToken)).Single(entry => entry.Name == "payment");
        entry.Kind.ShouldBe(JournalEntryKind.EventWait);
        entry.EventId.ShouldNotBeNull();
        entry.Result.ShouldBe("""{"$varig.event":"payment-refused","payload":{"reason":"no money"}}""");
    }

    [Fact]
    public async Task AWaitWithoutAnExpectedEventFailsTheRun()
    {
        // Arrange
        await using var host = CreateHost();

        // Act
        var run = await host.StartAsync<ExpectedEventsWorkflow>("any-1", "input", _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe("System.ArgumentException");
        run.Error.Message.ShouldContain("expects no event");
    }

    [Fact]
    public async Task TwoExpectedTypesWithOneEventNameFailTheRun()
    {
        // Arrange
        await using var host = CreateHost(
            varig => varig.AddEvent<PaymentRefused>(nameof(PaymentReceived)),
            ExpectedEvent.Of<PaymentReceived>("order-1"),
            ExpectedEvent.Of<PaymentRefused>("order-1"));

        // Act
        var run = await host.StartAsync<ExpectedEventsWorkflow>("any-1", "input", _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe("System.ArgumentException");
        run.Error.Message.ShouldContain("have the same event name, 'PaymentReceived'");
    }

    [Fact]
    public async Task ChangingAWaitToOneEventFailsARunThatTookAnyEvent()
    {
        // Act
        var run = await RunAcrossDeploymentsAsync<PaymentWorkflow, OnePaymentWorkflow>();

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Message.ShouldContain("now waits for one event with that name");
    }

    [Fact]
    public async Task ChangingAWaitToAnyEventFailsARunThatTookOneEvent()
    {
        // Act
        var run = await RunAcrossDeploymentsAsync<OnePaymentWorkflow, PaymentWorkflow>();

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Message.ShouldContain("now waits for any of several events with that name");
    }

    [Fact]
    public async Task RemovingTheEventThatARunTookFromItsWaitFailsTheRun()
    {
        // Act
        var run = await RunAcrossDeploymentsAsync<PaymentWorkflow, RefusalWorkflow>();

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Message.ShouldContain("took an event named 'PaymentReceived'");
    }

    private static async Task<WorkflowRun> RunAcrossDeploymentsAsync<TBefore, TAfter>()
        where TBefore : Workflow
        where TAfter : Workflow
    {
        await using var deployments = new Deployments();
        var before = deployments.Deploy(varig => varig.AddWorkflow<TBefore>(Payment));
        await before.StartAsync<TBefore>("payment-1");
        await before.Client.PublishEventAsync("input", new PaymentReceived(25), TestContext.Current.CancellationToken);
        await before.RunUntilIdleAsync();
        var after = deployments.Deploy(varig => varig.AddWorkflow<TAfter>(Payment));
        deployments.TimeProvider.Advance(PaymentWorkflow.SettleTime);
        await after.RunUntilIdleAsync();
        return await deployments.GetRunAsync("payment-1");
    }

    private static WorkflowTestHost CreateHost(params IReadOnlyList<ExpectedEvent> events) => CreateHost(static _ => { }, events);

    private static WorkflowTestHost CreateHost(Action<VarigBuilder> configureVarig, params IReadOnlyList<ExpectedEvent> events) =>
        WorkflowTestHost.Create(
            varig => configureVarig(varig
                .AddWorkflow<PaymentWorkflow>()
                .AddWorkflow<OrderAndPaymentWorkflow>()
                .AddWorkflow<ExpectedEventsWorkflow>()),
            services => services.AddSingleton(events));
}
