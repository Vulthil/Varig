namespace Varig;

/// <summary>
/// An exception as the journal keeps it. The exception object itself is not stored, so a replay can rebuild the same
/// failure on any instance and after any redeploy.
/// </summary>
/// <param name="Type">The full name of the exception's type, such as <c>System.Net.Http.HttpRequestException</c>.</param>
/// <param name="Message">The exception's message.</param>
public sealed record WorkflowError(string Type, string Message)
{
    /// <summary>Creates the stored form of an exception.</summary>
    /// <param name="exception">The exception to store.</param>
    /// <returns>The exception's type name and message.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public static WorkflowError FromException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new WorkflowError(exception.GetType().FullName ?? exception.GetType().Name, exception.Message);
    }
}
