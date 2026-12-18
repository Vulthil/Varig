namespace Varig.Tests;

public sealed class WorkflowCanceledExceptionTests
{
    [Fact]
    public void TheMessageNamesTheRunAndTheReason()
    {
        // Act
        var exception = new WorkflowCanceledException("order-42", "The customer changed plans.");

        // Assert
        exception.Message.ShouldBe("Workflow run 'order-42' was canceled: The customer changed plans.");
        exception.WorkflowId.ShouldBe("order-42");
        exception.Reason.ShouldBe("The customer changed plans.");
    }

    [Fact]
    public void TheMessageNamesOnlyTheRunWhenTheCancelGaveNoReason()
    {
        // Act
        var exception = new WorkflowCanceledException("order-42", reason: null);

        // Assert
        exception.Message.ShouldBe("Workflow run 'order-42' was canceled.");
        exception.Reason.ShouldBeNull();
    }
}
