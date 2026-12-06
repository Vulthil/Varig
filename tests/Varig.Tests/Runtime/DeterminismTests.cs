using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class DeterminismTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task NowIsTheSameOnEveryReplay()
    {
        // Arrange
        await using var host = TestHost.Create();
        var startedAt = host.TimeProvider.GetUtcNow();
        await host.StartAsync<ClockWorkflow>("clock-1", "input", _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromHours(1), _cancellationToken);

        // Assert
        host.SideEffects().Calls.ShouldBe(
        [
            $"start {startedAt:O}",
            $"after work {startedAt:O}",
            $"start {startedAt:O}",
            $"after work {startedAt:O}",
            $"after pause {startedAt + TimeSpan.FromHours(1):O}",
        ]);
    }
}
