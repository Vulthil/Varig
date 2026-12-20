using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class StartRunTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARunBuiltEarlierKeepsTheTimeItWasBuiltAndExecutes()
    {
        // Arrange
        await using var host = TestHost.Create();
        var built = CreateRun(host, "order-1");
        host.TimeProvider.Advance(TimeSpan.FromMinutes(5));

        // Act
        var started = await host.Client.StartRunAsync(built, _cancellationToken);
        await host.RunUntilIdleAsync(_cancellationToken);

        // Assert
        started.ShouldBe(built);
        (await host.GetResultAsync<OrderResult>("order-1", _cancellationToken)).ShouldBe(new OrderResult("reservation-1"));
    }

    [Fact]
    public async Task ARunSerializedWithDefaultJsonSettingsStartsAfterItIsReadBack()
    {
        // Arrange
        await using var host = TestHost.Create();
        var built = CreateRun(host, "order-1");
        var readBack = JsonSerializer.Deserialize<WorkflowRun>(JsonSerializer.Serialize(built)).ShouldNotBeNull();

        // Act
        await host.Client.StartRunAsync(readBack, _cancellationToken);
        await host.RunUntilIdleAsync(_cancellationToken);

        // Assert
        readBack.ShouldBe(built);
        (await host.GetResultAsync<OrderResult>("order-1", _cancellationToken)).ShouldBe(new OrderResult("reservation-1"));
    }

    [Fact]
    public async Task StartingARunWithAnExistingIdReturnsTheExistingRun()
    {
        // Arrange
        await using var host = TestHost.Create();
        var first = await host.Client.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);
        host.TimeProvider.Advance(TimeSpan.FromMinutes(5));

        // Act
        var second = await host.Client.StartRunAsync(CreateRun(host, "order-1"), _cancellationToken);

        // Assert
        second.ShouldBe(first);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("leased")]
    [InlineData("child")]
    public async Task StartingARunThatIsNotNewIsRejected(string change)
    {
        // Arrange
        await using var host = TestHost.Create();
        var built = CreateRun(host, "order-1");
        var run = change switch
        {
            "completed" => built with { Status = WorkflowStatus.Completed },
            "leased" => built with { Lease = new WorkflowLease
            {
                WorkflowId = "order-1",
                Id = Guid.NewGuid(),
                Owner = "owner",
                ExpiresAt = built.CreatedAt,
            } },
            _ => built with { ParentWorkflowId = "parent-1" },
        };

        // Act
        var act = () => host.Client.StartRunAsync(run, _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<ArgumentException>();
        (await host.Client.GetRunAsync("order-1", _cancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task StartingARunWhoseIdHasAColonIsRejected()
    {
        // Arrange
        await using var host = TestHost.Create();
        var run = CreateRun(host, "order-1") with { Id = "parent-1:child" };

        // Act
        var act = () => host.Client.StartRunAsync(run, _cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<ArgumentException>()).ParamName.ShouldBe("run");
        (await host.Client.GetRunAsync("parent-1:child", _cancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task StartingARunWithTheIdOfARunOfAnotherWorkflowIsRejected()
    {
        // Arrange
        await using var host = TestHost.Create();
        await host.Client.StartAsync<TrialWorkflow>("order-1", "customer-1", _cancellationToken);

        // Act
        var act = () => host.Client.StartRunAsync(CreateRun(host, "order-1"), _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<InvalidOperationException>();
    }

    private static WorkflowRun CreateRun(WorkflowTestHost host, string workflowId) =>
        host.Services.GetRequiredService<IWorkflowRunFactory>().CreateRun<OrderWorkflow>(workflowId, new OrderInput("1"));
}
