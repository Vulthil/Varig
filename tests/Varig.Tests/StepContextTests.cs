namespace Varig.Tests;

public sealed class StepContextTests
{
    [Fact]
    public void IdempotencyKeyJoinsTheWorkflowIdAndTheStepName()
    {
        // Arrange
        var stepContext = new StepContext("onboarding-42", "charge", Attempt: 1, CancellationToken.None);

        // Act
        var key = stepContext.IdempotencyKey;

        // Assert
        key.ShouldBe("onboarding-42:charge");
    }

    [Fact]
    public void IdempotencyKeyIsTheSameOnEveryAttempt()
    {
        // Arrange
        var firstAttempt = new StepContext("onboarding-42", "charge", Attempt: 1, CancellationToken.None);

        // Act
        var thirdAttempt = firstAttempt with { Attempt = 3 };

        // Assert
        thirdAttempt.IdempotencyKey.ShouldBe(firstAttempt.IdempotencyKey);
    }
}
