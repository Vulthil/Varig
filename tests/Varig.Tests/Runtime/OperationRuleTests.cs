using Varig.Storage;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class OperationRuleTests
{
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task TwoOperationsAtTheSameTimeFailTheRun()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<ParallelWorkflow>("parallel-1", "input", _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe("System.InvalidOperationException");
        run.Error.Message.ShouldContain("one durable operation at a time");
    }

    [Fact]
    public async Task ANameUsedTwiceInOneRunFailsTheRun()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<DuplicateNameWorkflow>("duplicate-1", "input", _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe("System.InvalidOperationException");
        run.Error.Message.ShouldContain("already has the name 'send'");
    }

    [Fact]
    public async Task ANameWithAColonFailsTheRun()
    {
        // Arrange
        await using var host = TestHost.Create();

        // Act
        var run = await host.StartAsync<ColonNameWorkflow>("colon-1", "input", _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe("System.ArgumentException");
        run.Error.Message.ShouldContain("contains ':'");
    }
}
