using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class GetResultTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheClientReadsARecordResultWithTheJsonSettingsVarigWroteItWith()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Act
        var result = await host.Client.GetResultAsync<OrderResult>("order-1", _cancellationToken);

        // Assert
        result.ShouldBe(new OrderResult("reservation-1"));
    }

    [Fact]
    public async Task TheClientRejectsTheResultOfARunThatHasNotCompleted()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<TrialWorkflow>("trial-1", "customer-1", _cancellationToken);

        // Act
        var act = () => host.Client.GetResultAsync<string>("trial-1", _cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<InvalidOperationException>()).Message
            .ShouldBe("Workflow run 'trial-1' is Parked, not Completed.");
    }

    [Fact]
    public async Task TheClientNamesTheErrorOfAFailedRunWhenItRejectsItsResult()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 3, CatchFailure: false), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Act
        var act = () => host.Client.GetResultAsync<int>("flaky-1", _cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<InvalidOperationException>()).Message.ShouldBe(
            "Workflow run 'flaky-1' is Failed, not Completed. Varig.StepFailedException: Step 'call' failed after 3 attempt(s): System.TimeoutException: Attempt 3 timed out.");
    }

    [Fact]
    public async Task TheClientRejectsTheResultOfAnIdThatNoRunHas()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var act = () => host.Client.GetResultAsync<OrderResult>("order-1", _cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<InvalidOperationException>()).Message.ShouldBe("No workflow run has the id 'order-1'.");
    }
}
