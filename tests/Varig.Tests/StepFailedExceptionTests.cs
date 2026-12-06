namespace Varig.Tests;

public sealed class StepFailedExceptionTests
{
    [Fact]
    public void TheMessageNamesTheStepTheAttemptsAndTheError()
    {
        // Arrange
        var error = WorkflowError.FromException(new TimeoutException("The payment service did not answer."));

        // Act
        var exception = new StepFailedException("charge", attempts: 5, error);

        // Assert
        exception.Message.ShouldBe("Step 'charge' failed after 5 attempt(s): System.TimeoutException: The payment service did not answer.");
        exception.StepName.ShouldBe("charge");
        exception.Attempts.ShouldBe(5);
        exception.Error.ShouldBe(error);
    }
}
