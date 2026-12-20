namespace Varig.Tests;

public sealed class StepContextTests
{
    [Fact]
    public void IdempotencyKeyJoinsTheWorkflowIdAndTheStepName()
    {
        // Arrange
        var stepContext = new StepContext
        {
            WorkflowId = "onboarding-42",
            StepName = "charge",
            Attempt = 1,
            CancellationToken = CancellationToken.None,
        };

        // Act
        var key = stepContext.IdempotencyKey;

        // Assert
        key.ShouldBe("onboarding-42:charge");
    }

    [Fact]
    public void IdempotencyKeyIsTheSameOnEveryAttempt()
    {
        // Arrange
        var firstAttempt = new StepContext
        {
            WorkflowId = "onboarding-42",
            StepName = "charge",
            Attempt = 1,
            CancellationToken = CancellationToken.None,
        };

        // Act
        var thirdAttempt = firstAttempt with { Attempt = 3 };

        // Assert
        thirdAttempt.IdempotencyKey.ShouldBe(firstAttempt.IdempotencyKey);
    }
}
