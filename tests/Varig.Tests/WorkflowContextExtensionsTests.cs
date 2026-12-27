using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests;

public sealed class WorkflowContextExtensionsTests
{
    private readonly RecordingWorkflowContext _context = new("onboarding-42");

    [Fact]
    public async Task AStepNamedByAnEnumMemberIsJournaledUnderTheMemberName()
    {
        // Act
        await _context.StepAsync(OnboardingStep.Provision, _ => Task.FromResult("service-7"));

        // Assert
        _context.Operations.ShouldBe([new RecordedOperation("Step", "Provision")]);
    }

    [Fact]
    public async Task AStepNamedByAnEnumMemberPassesItsRetryPolicyOn()
    {
        // Arrange
        var retryPolicy = RetryPolicy.Exponential(maxAttempts: 5);

        // Act
        await _context.StepAsync(OnboardingStep.Charge, _ => Task.CompletedTask, retryPolicy);

        // Assert
        _context.Operations.ShouldBe([new RecordedOperation("Step", "Charge", retryPolicy)]);
    }

    [Fact]
    public async Task AMessageNamedByAnEnumMemberIsJournaledUnderTheMemberName()
    {
        // Act
        await _context.SendAsync(OnboardingStep.Provision, new ProvisionConfirmed("active"));

        // Assert
        _context.Operations.ShouldBe([new RecordedOperation("Message", "Provision")]);
    }

    [Fact]
    public async Task ATimerNamedByAnEnumMemberIsJournaledUnderTheMemberName()
    {
        // Act
        await _context.SleepAsync(OnboardingStep.TrialPeriod, TimeSpan.FromDays(14));

        // Assert
        _context.Operations.ShouldBe([new RecordedOperation("Timer", "TrialPeriod")]);
    }

    [Fact]
    public async Task AnEventWaitNamedByAnEnumMemberIsJournaledUnderTheMemberName()
    {
        // Act
        await _context.WaitForEventAsync<string>(OnboardingStep.ProvisionConfirmed, "service-7", TimeSpan.FromHours(2));

        // Assert
        _context.Operations.ShouldBe([new RecordedOperation("EventWait", "ProvisionConfirmed")]);
    }

    [Fact]
    public async Task AWaitForAnyEventNamedByAnEnumMemberIsJournaledUnderTheMemberName()
    {
        // Act
        await _context.WaitForAnyEventAsync(
            OnboardingStep.ProvisionConfirmed,
            [ExpectedEvent.Of<string>("service-7")],
            TimeSpan.FromHours(2));

        // Assert
        _context.Operations.ShouldBe([new RecordedOperation("AnyEventWait", "ProvisionConfirmed")]);
    }

    [Fact]
    public async Task AChildStartedByAnEnumMemberIsJournaledUnderTheMemberName()
    {
        // Act
        var child = await _context.StartChildAsync<OrderWorkflow, OrderResult>(OnboardingStep.Provision, new OrderInput("1"));

        // Assert
        _context.Operations.ShouldBe([new RecordedOperation("ChildWorkflow", "Provision")]);
        child.WorkflowId.ShouldBe("onboarding-42:Provision");
    }

    [Fact]
    public async Task AChildRunByAnEnumMemberIsJournaledUnderTheMemberName()
    {
        // Act
        await _context.RunChildAsync<OrderWorkflow, OrderResult>(OnboardingStep.Provision, new OrderInput("1"));

        // Assert
        _context.Operations.ShouldBe([new RecordedOperation("ChildWorkflow", "Provision")]);
    }

    [Fact]
    public async Task AnUndefinedEnumValueCannotNameAnOperation()
    {
        // Act
        var act = () => _context.StepAsync((OnboardingStep)42, _ => Task.CompletedTask);

        // Assert
        await act.ShouldThrowAsync<ArgumentException>();
        _context.Operations.ShouldBeEmpty();
    }

    [Fact]
    public async Task AStepWithoutARetryPolicyAsksForTheEngineDefault()
    {
        // Arrange
        IWorkflowContext context = _context;

        // Act
        await context.StepAsync("provision", _ => Task.FromResult(1));

        // Assert
        _context.Operations.ShouldBe([new RecordedOperation("Step", "provision", RetryPolicy: null)]);
    }

    [Fact]
    public void NewGuidIsTheSameForTheSameWorkflowAndName()
    {
        // Arrange
        var otherInstance = new RecordingWorkflowContext("onboarding-42");

        // Act
        var first = _context.NewGuid("invoice-id");
        var second = otherInstance.NewGuid("invoice-id");

        // Assert
        second.ShouldBe(first);
    }

    [Fact]
    public void NewGuidDiffersForAnotherName()
    {
        // Act
        var invoiceId = _context.NewGuid("invoice-id");
        var receiptId = _context.NewGuid("receipt-id");

        // Assert
        receiptId.ShouldNotBe(invoiceId);
    }

    [Fact]
    public void NewGuidDiffersForAnotherWorkflow()
    {
        // Arrange
        var otherWorkflow = new RecordingWorkflowContext("onboarding-43");

        // Act
        var first = _context.NewGuid("invoice-id");
        var second = otherWorkflow.NewGuid("invoice-id");

        // Assert
        second.ShouldNotBe(first);
    }

    [Fact]
    public void NewGuidKeepsTheWorkflowIdAndTheNameApart()
    {
        // Arrange
        var ab = new RecordingWorkflowContext("ab");
        var a = new RecordingWorkflowContext("a");

        // Act
        var first = ab.NewGuid("c");
        var second = a.NewGuid("bc");

        // Assert
        second.ShouldNotBe(first);
    }

    [Fact]
    public void NewGuidIsAVersion8Guid()
    {
        // Act
        var guid = _context.NewGuid("invoice-id");

        // Assert
        guid.Version.ShouldBe(8);
    }

    [Fact]
    public void NewGuidNamedByAnEnumMemberEqualsNewGuidNamedByTheMemberName()
    {
        // Act
        var byEnum = _context.NewGuid(OnboardingStep.Charge);
        var byName = _context.NewGuid("Charge");

        // Assert
        byEnum.ShouldBe(byName);
    }

    [Fact]
    public void NewGuidNeverChangesBetweenVersionsOfVarig()
    {
        // Act
        var guid = new RecordingWorkflowContext("order-1").NewGuid("invoice-id");

        // Assert
        guid.ShouldBe(Guid.Parse("07ce421d-442b-8fde-8c04-b52e0487a374"));
    }
}
