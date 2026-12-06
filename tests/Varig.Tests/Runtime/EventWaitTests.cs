using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class EventWaitTests
{
    private static readonly ConfirmationInput WaitAtOnce = new("service-7", TimeSpan.Zero);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AWaitParksTheRunUntilItsTimeout()
    {
        // Arrange
        await using var host = TestHost.Create();
        var startedAt = host.TimeProvider.GetUtcNow();

        // Act
        var run = await host.StartAsync<ConfirmationWorkflow>("confirmation-1", WaitAtOnce, _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Parked);
        run.WakeAt.ShouldBe(startedAt + TimeSpan.FromHours(2));
    }

    [Fact]
    public async Task AnEventWithTheCorrelationKeyWakesTheWaitingRun()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<ConfirmationWorkflow>("confirmation-1", WaitAtOnce, _cancellationToken);

        // Act
        var woken = await host.PublishEventAsync("service-7", new ProvisionConfirmed("active"), _cancellationToken);

        // Assert
        woken.ShouldBe(1);
        (await host.GetResultAsync<string>("confirmation-1", _cancellationToken)).ShouldBe("active");
    }

    [Fact]
    public async Task AnEventWithAnotherCorrelationKeyLeavesTheRunParked()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<ConfirmationWorkflow>("confirmation-1", WaitAtOnce, _cancellationToken);

        // Act
        var woken = await host.PublishEventAsync("service-8", new ProvisionConfirmed("active"), _cancellationToken);

        // Assert
        woken.ShouldBe(0);
        (await host.GetRunAsync("confirmation-1", _cancellationToken)).Status.ShouldBe(WorkflowStatus.Parked);
    }

    [Fact]
    public async Task AnEventThatArrivesBeforeTheWaitIsFoundByTheWait()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<ConfirmationWorkflow>(
            "confirmation-1",
            new ConfirmationInput("service-7", TimeSpan.FromMinutes(10)),
            _cancellationToken);
        await host.PublishEventAsync("service-7", new ProvisionConfirmed("active"), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(10), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("confirmation-1", _cancellationToken)).ShouldBe("active");
    }

    [Fact]
    public async Task AnEventPublishedBeforeTheRunStartedIsNotFound()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.PublishEventAsync("service-7", new ProvisionConfirmed("stale"), _cancellationToken);
        host.TimeProvider.Advance(TimeSpan.FromSeconds(1));
        await host.StartAsync<ConfirmationWorkflow>("confirmation-1", WaitAtOnce, _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromHours(2), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("confirmation-1", _cancellationToken)).ShouldBe("timed-out");
    }

    [Fact]
    public async Task AWaitWithoutAnEventReturnsNullAfterItsTimeout()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<ConfirmationWorkflow>("confirmation-1", WaitAtOnce, _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromHours(2), _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("confirmation-1", _cancellationToken)).ShouldBe("timed-out");
    }

    [Fact]
    public async Task AnEventTypeRegisteredUnderAnotherNameIsStoredUnderThatName()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig
            .AddWorkflow<ConfirmationWorkflow>()
            .AddEvent<ProvisionConfirmed>("provision-confirmed"));
        await host.Client.StartAsync<ConfirmationWorkflow>("confirmation-1", WaitAtOnce, _cancellationToken);

        // Act
        await host.Client.PublishEventAsync("service-7", new ProvisionConfirmed("active"), _cancellationToken);

        // Assert
        var stored = await host.Store.FindEventAsync("confirmation-1", "provision-confirmed", "service-7", _cancellationToken);
        stored.ShouldNotBeNull().Payload.ShouldBe("""{"status":"active"}""");
    }
}
