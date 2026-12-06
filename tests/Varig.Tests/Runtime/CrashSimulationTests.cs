using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class CrashSimulationTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ACrashBeforeAStepResultIsSavedRunsTheStepAgain()
    {
        // Arrange
        await using var host = TestHost.Create();
        host.SimulateCrash("charge", CrashPoint.BeforeSave);

        // Act
        await host.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Assert
        (await host.GetResultAsync<OrderResult>("order-1", _cancellationToken)).ShouldBe(new OrderResult("reservation-1"));
        host.SideEffects().Calls.ShouldBe(["reserve", "charge order-1:charge", "charge order-1:charge"]);
    }

    [Fact]
    public async Task ACrashAfterAStepResultIsSavedDoesNotRunTheStepAgain()
    {
        // Arrange
        await using var host = TestHost.Create();
        host.SimulateCrash("reserve", CrashPoint.AfterSave);

        // Act
        await host.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Assert
        (await host.GetResultAsync<OrderResult>("order-1", _cancellationToken)).ShouldBe(new OrderResult("reservation-1"));
        host.SideEffects().Calls.ShouldBe(["reserve", "charge order-1:charge"]);
    }
}
