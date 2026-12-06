namespace Varig.Tests;

public sealed class RetryPolicyTests
{
    private static readonly InvalidOperationException Failure = new("Boom");

    [Fact]
    public void NoneNeverRetries()
    {
        // Act
        var delay = RetryPolicy.None.GetRetryDelay(1, Failure);

        // Assert
        RetryPolicy.None.MaxAttempts.ShouldBe(1);
        delay.ShouldBeNull();
    }

    [Fact]
    public void FixedWaitsTheSameDelayBeforeEveryRetry()
    {
        // Arrange
        var policy = RetryPolicy.Fixed(maxAttempts: 4, TimeSpan.FromSeconds(5));

        // Act
        var delays = Enumerable.Range(1, 4).Select(attempt => policy.GetRetryDelay(attempt, Failure)).ToList();

        // Assert
        delays.ShouldBe([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), null]);
    }

    [Fact]
    public void ExponentialMultipliesTheDelayAfterEachFailedAttempt()
    {
        // Arrange
        var policy = RetryPolicy.Exponential(maxAttempts: 5, initialDelay: TimeSpan.FromSeconds(1));

        // Act
        var delays = Enumerable.Range(1, 5).Select(attempt => policy.GetRetryDelay(attempt, Failure)).ToList();

        // Assert
        delays.ShouldBe([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8), null]);
    }

    [Fact]
    public void ExponentialStopsGrowingAtTheMaxDelay()
    {
        // Arrange
        var policy = RetryPolicy.Exponential(
            maxAttempts: 10,
            initialDelay: TimeSpan.FromSeconds(1),
            backoffMultiplier: 3,
            maxDelay: TimeSpan.FromSeconds(5));

        // Act
        var delays = Enumerable.Range(1, 3).Select(attempt => policy.GetRetryDelay(attempt, Failure)).ToList();

        // Assert
        delays.ShouldBe([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5)]);
    }

    [Fact]
    public void ExponentialUsesOneSecondAndTenMinutesByDefault()
    {
        // Act
        var policy = RetryPolicy.Exponential(maxAttempts: 3);

        // Assert
        policy.InitialDelay.ShouldBe(TimeSpan.FromSeconds(1));
        policy.BackoffMultiplier.ShouldBe(2);
        policy.MaxDelay.ShouldBe(TimeSpan.FromMinutes(10));
    }

    [Fact]
    public void AHugeAttemptNumberGivesTheMaxDelayInsteadOfOverflowing()
    {
        // Arrange
        var policy = RetryPolicy.Exponential(maxAttempts: int.MaxValue);

        // Act
        var delay = policy.GetRetryDelay(5_000, Failure);

        // Assert
        delay.ShouldBe(TimeSpan.FromMinutes(10));
    }

    [Fact]
    public void AnExceptionThatShouldRetryRejectsFailsTheStepAtOnce()
    {
        // Arrange
        var policy = RetryPolicy.Exponential(maxAttempts: 5) with { ShouldRetry = exception => exception is TimeoutException };

        // Act
        var delay = policy.GetRetryDelay(1, Failure);

        // Assert
        delay.ShouldBeNull();
    }

    [Fact]
    public void AnExceptionThatShouldRetryAcceptsKeepsTheBackoff()
    {
        // Arrange
        var policy = RetryPolicy.Exponential(maxAttempts: 5) with { ShouldRetry = exception => exception is TimeoutException };

        // Act
        var delay = policy.GetRetryDelay(2, new TimeoutException());

        // Assert
        delay.ShouldBe(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void AnAttemptNumberBelowOneIsRejected()
    {
        // Act
        Action act = () => RetryPolicy.None.GetRetryDelay(0, Failure);

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ZeroMaxAttemptsIsRejected()
    {
        // Act
        var act = () => RetryPolicy.Fixed(maxAttempts: 0, TimeSpan.FromSeconds(1));

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ANegativeDelayIsRejected()
    {
        // Act
        var act = () => RetryPolicy.Fixed(maxAttempts: 3, TimeSpan.FromSeconds(-1));

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ABackoffMultiplierBelowOneOrNotFiniteIsRejected(double backoffMultiplier)
    {
        // Act
        var act = () => RetryPolicy.Exponential(maxAttempts: 3, backoffMultiplier: backoffMultiplier);

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void AWithExpressionIsValidatedToo()
    {
        // Act
        var act = () => RetryPolicy.None with { MaxAttempts = 0 };

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }
}
