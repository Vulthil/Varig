namespace Varig.Tests;

public sealed class WorkflowErrorTests
{
    [Fact]
    public void FromExceptionKeepsTheFullTypeNameAndTheMessage()
    {
        // Arrange
        var exception = new HttpRequestException("The provisioning API returned 503.");

        // Act
        var error = WorkflowError.FromException(exception);

        // Assert
        error.ShouldBe(new WorkflowError
        {
            Type = "System.Net.Http.HttpRequestException",
            Message = "The provisioning API returned 503.",
        });
    }

    [Fact]
    public void FromExceptionKeepsWhereAThrownExceptionWasThrown()
    {
        // Arrange
        var exception = Should.Throw<InvalidOperationException>(DeclinePayment);

        // Act
        var error = WorkflowError.FromException(exception);

        // Assert
        error.StackTrace.ShouldBe(exception.StackTrace);
        error.StackTrace.ShouldNotBeNull().ShouldContain(nameof(DeclinePayment));
    }

    private static void DeclinePayment() => throw new InvalidOperationException("Declined.");
}
