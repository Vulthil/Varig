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

    [Fact]
    public async Task NowIsKeptToTheMicrosecond()
    {
        // Arrange
        await using var host = TestHost.Create();
        var startedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        host.TimeProvider.SetUtcNow(startedAt.AddTicks(7));

        // Act
        await host.StartAsync<ClockWorkflow>("clock-1", "input", _cancellationToken);

        // Assert
        host.SideEffects().Calls.ShouldBe([$"start {startedAt:O}", $"after work {startedAt:O}"]);
    }
}
