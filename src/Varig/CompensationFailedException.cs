namespace Varig;

/// <summary>
/// Thrown when one or more undo actions of a <see cref="Compensation"/> fail for good: they threw, and their retry
/// policies allow no more attempts.
/// </summary>
/// <remarks>
/// Compensation runs every undo action, even after one fails for good, and then throws this exception. Each failure is
/// journaled, so every replay throws this exception again. An uncaught one fails the run.
/// </remarks>
public sealed class CompensationFailedException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="CompensationFailedException"/> class.</summary>
    public CompensationFailedException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="CompensationFailedException"/> class with a message.</summary>
    /// <param name="message">The message that describes the failure.</param>
    public CompensationFailedException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CompensationFailedException"/> class with a message and a cause.
    /// </summary>
    /// <param name="message">The message that describes the failure.</param>
    /// <param name="innerException">The exception that caused the failure.</param>
    public CompensationFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="CompensationFailedException"/> class for failed undo actions.</summary>
    /// <param name="failures">The failure of each undo action that failed for good, in the order the undo actions ran.</param>
    /// <param name="cause">
    /// The exception that left <see cref="Workflow{TInput, TResult}.RunAsync"/> and made Varig run the undo actions, or
    /// <see langword="null"/> when the workflow ran them with <see cref="Compensation.CompensateAsync"/>. It becomes the
    /// <see cref="Exception.InnerException"/>.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="failures"/> is <see langword="null"/>.</exception>
    public CompensationFailedException(IReadOnlyList<StepFailedException> failures, Exception? cause)
        : base(CreateMessage(failures, cause), cause)
    {
        Failures = [.. failures];
    }

    /// <summary>Gets the failure of each undo action that failed for good.</summary>
    /// <value>The failures, in the order the undo actions ran; empty when the exception was created without them.</value>
    public IReadOnlyList<StepFailedException> Failures { get; } = [];

    private static string CreateMessage(IReadOnlyList<StepFailedException> failures, Exception? cause)
    {
        ArgumentNullException.ThrowIfNull(failures);
        var message =
            $"Compensation did not complete: {failures.Count} undo action(s) failed for good. {string.Join(" ", failures.Select(failure => failure.Message))}";
        return cause is null ? message : $"{message} The run failed with {cause.GetType().FullName}: {cause.Message}";
    }
}
