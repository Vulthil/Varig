namespace Varig;

/// <summary>
/// An exception as the journal keeps it. The exception object itself is not stored, so a replay can rebuild the same
/// failure on any instance and after any redeploy.
/// </summary>
public sealed record WorkflowError
{
    /// <summary>Gets the full name of the exception's type.</summary>
    /// <value>The type name, such as <c>System.Net.Http.HttpRequestException</c>.</value>
    public required string Type { get; init; }

    /// <summary>Gets the exception's message.</summary>
    /// <value>The message.</value>
    public required string Message { get; init; }

    /// <summary>Gets where the exception was thrown, to find the cause of a failure.</summary>
    /// <value>
    /// The exception's stack trace when it was thrown; <see langword="null"/> when it was never thrown, or when Varig
    /// made the error without an exception. A replay never reads it, so it can differ from one execution to the next.
    /// </value>
    public string? StackTrace { get; init; }

    /// <summary>Creates the stored form of an exception.</summary>
    /// <param name="exception">The exception to store.</param>
    /// <returns>The exception's type name, message and stack trace.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
    public static WorkflowError FromException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new WorkflowError
        {
            Type = exception.GetType().FullName ?? exception.GetType().Name,
            Message = exception.Message,
            StackTrace = exception.StackTrace,
        };
    }
}
