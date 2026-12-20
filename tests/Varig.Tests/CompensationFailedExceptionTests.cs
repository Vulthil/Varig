namespace Varig.Tests;

public sealed class CompensationFailedExceptionTests
{
    private static readonly StepFailedException[] Failures =
    [
        new("cancel-hotel", attempts: 2, new WorkflowError
        {
            Type = "System.TimeoutException",
            Message = "The hotel did not answer.",
        }),
        new("cancel-flight", attempts: 1, new WorkflowError
        {
            Type = "System.InvalidOperationException",
            Message = "The flight has left.",
        }),
    ];

    [Fact]
    public void TheMessageNamesEveryFailedUndoAction()
    {
        // Act
        var exception = new CompensationFailedException(Failures, cause: null);

        // Assert
        exception.Message.ShouldBe(
            "Compensation did not complete: 2 undo action(s) failed for good. "
            + "Step 'cancel-hotel' failed after 2 attempt(s): System.TimeoutException: The hotel did not answer. "
            + "Step 'cancel-flight' failed after 1 attempt(s): System.InvalidOperationException: The flight has left.");
        exception.Failures.ShouldBe(Failures);
        exception.InnerException.ShouldBeNull();
    }

    [Fact]
    public void TheMessageEndsWithTheFailureThatStartedTheCompensation()
    {
        // Arrange
        var cause = new InvalidOperationException("The card was declined.");

        // Act
        var exception = new CompensationFailedException(Failures[..1], cause);

        // Assert
        exception.Message.ShouldEndWith(
            "The hotel did not answer. The run failed with System.InvalidOperationException: The card was declined.");
        exception.InnerException.ShouldBeSameAs(cause);
    }
}
