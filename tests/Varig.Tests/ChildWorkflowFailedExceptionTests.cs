namespace Varig.Tests;

public sealed class ChildWorkflowFailedExceptionTests
{
    [Fact]
    public void TheMessageNamesTheChildItsRunAndTheError()
    {
        // Arrange
        var error = WorkflowError.FromException(new InvalidOperationException("The router is out of stock."));

        // Act
        var exception = new ChildWorkflowFailedException("provision", "order-42:provision", error);

        // Assert
        exception.Message.ShouldBe(
            "Child workflow 'provision' (run 'order-42:provision') failed: System.InvalidOperationException: The router is out of stock.");
        exception.ChildName.ShouldBe("provision");
        exception.ChildWorkflowId.ShouldBe("order-42:provision");
        exception.Error.ShouldBe(error);
    }
}
