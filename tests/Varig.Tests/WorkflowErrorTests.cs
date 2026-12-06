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
        error.ShouldBe(new WorkflowError("System.Net.Http.HttpRequestException", "The provisioning API returned 503."));
    }
}
