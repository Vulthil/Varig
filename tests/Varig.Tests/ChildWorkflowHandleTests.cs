namespace Varig.Tests;

public sealed class ChildWorkflowHandleTests
{
    [Fact]
    public async Task GettingTheResultTwiceWaitsForTheChildOnce()
    {
        // Arrange
        var waits = 0;
        var child = new ChildWorkflow<string>("child", "parent-1:child", () =>
        {
            waits++;
            return Task.FromResult("done");
        });

        // Act
        var first = await child.GetResultAsync();
        var second = await child.GetResultAsync();

        // Assert
        (first, second).ShouldBe(("done", "done"));
        waits.ShouldBe(1);
    }
}
