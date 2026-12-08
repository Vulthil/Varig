namespace Varig.Tests;

public sealed class CompensationTests
{
    private readonly RecordingWorkflowContext _context = new("trip-1");

    [Fact]
    public async Task CompensateAsyncRunsEachUndoActionAsAStepNewestFirst()
    {
        // Arrange
        var retryPolicy = RetryPolicy.Fixed(maxAttempts: 3, TimeSpan.FromMinutes(1));
        var compensation = new Compensation(_context);
        compensation.Add("cancel-flight", _ => Task.CompletedTask);
        compensation.Add("cancel-hotel", _ => Task.CompletedTask, retryPolicy);

        // Act
        await compensation.CompensateAsync();

        // Assert
        _context.Operations.ShouldBe(
            [new RecordedOperation("Step", "cancel-hotel", retryPolicy), new RecordedOperation("Step", "cancel-flight")]);
    }

    [Fact]
    public async Task AnUndoActionNamedByAnEnumMemberRunsUnderTheMemberName()
    {
        // Arrange
        var retryPolicy = RetryPolicy.Exponential(maxAttempts: 5);
        var compensation = new Compensation(_context);
        compensation.Add(OnboardingStep.Provision, _ => Task.CompletedTask);
        compensation.Add(OnboardingStep.Charge, _ => Task.CompletedTask, retryPolicy);

        // Act
        await compensation.CompensateAsync();

        // Assert
        _context.Operations.ShouldBe(
            [new RecordedOperation("Step", "Charge", retryPolicy), new RecordedOperation("Step", "Provision")]);
    }

    [Fact]
    public async Task CompensateAsyncRunsAnUndoActionOnlyOnce()
    {
        // Arrange
        var compensation = new Compensation(_context);
        compensation.Add("cancel-flight", _ => Task.CompletedTask);
        await compensation.CompensateAsync();

        // Act
        await compensation.CompensateAsync();

        // Assert
        _context.Operations.ShouldBe([new RecordedOperation("Step", "cancel-flight")]);
    }

    [Fact]
    public async Task ClearRemovesTheUndoActionsThatHaveNotRun()
    {
        // Arrange
        var compensation = new Compensation(_context);
        compensation.Add("cancel-flight", _ => Task.CompletedTask);
        compensation.Clear();

        // Act
        await compensation.CompensateAsync();

        // Assert
        _context.Operations.ShouldBeEmpty();
    }

    [Fact]
    public void AClearedUndoActionKeepsItsName()
    {
        // Arrange
        var compensation = new Compensation(_context);
        compensation.Add("cancel-flight", _ => Task.CompletedTask);
        compensation.Clear();

        // Act
        var act = () => compensation.Add("cancel-flight", _ => Task.CompletedTask);

        // Assert
        act.ShouldThrow<InvalidOperationException>();
    }

    [Fact]
    public void TwoUndoActionsCannotShareAName()
    {
        // Arrange
        var compensation = new Compensation(_context);
        compensation.Add("cancel-flight", _ => Task.CompletedTask);

        // Act
        var act = () => compensation.Add("cancel-flight", _ => Task.CompletedTask);

        // Assert
        act.ShouldThrow<InvalidOperationException>().Message.ShouldContain("already has the name 'cancel-flight'");
    }

    [Theory]
    [InlineData("cancel:flight")]
    [InlineData(" ")]
    public void AnUndoActionNeedsAValidOperationName(string name)
    {
        // Arrange
        var compensation = new Compensation(_context);

        // Act
        var act = () => compensation.Add(name, _ => Task.CompletedTask);

        // Assert
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void AnUndefinedEnumValueCannotNameAnUndoAction()
    {
        // Arrange
        var compensation = new Compensation(_context);

        // Act
        var act = () => compensation.Add((OnboardingStep)42, _ => Task.CompletedTask);

        // Assert
        act.ShouldThrow<ArgumentException>();
    }

    [Fact]
    public void ACompensationNeedsAContextAndEveryUndoActionNeedsWork()
    {
        // Arrange
        var compensation = new Compensation(_context);

        // Act
        var withoutContext = () => new Compensation(null!);
        var withoutWork = () => compensation.Add("cancel-flight", null!);

        // Assert
        withoutContext.ShouldThrow<ArgumentNullException>();
        withoutWork.ShouldThrow<ArgumentNullException>();
    }
}
