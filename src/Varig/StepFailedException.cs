namespace Varig;

/// <summary>
/// Thrown into workflow code when a step fails for good: it threw, and its retry policy allows no more attempts.
/// </summary>
/// <remarks>
/// <para>
/// The failure is journaled, so every replay throws this exception again at the same step.
/// </para>
/// <para>
/// Catch it in the workflow to complete the run with a failure result, after
/// <see cref="Compensation.CompensateAsync"/> when the workflow undoes its completed steps. An uncaught one fails the
/// run, and before that Varig runs the undo actions of the run's <see cref="Compensation"/> that have not run yet,
/// newest first.
/// </para>
/// </remarks>
public sealed class StepFailedException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="StepFailedException"/> class.</summary>
    public StepFailedException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="StepFailedException"/> class with a message.</summary>
    /// <param name="message">The message that describes the failure.</param>
    public StepFailedException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="StepFailedException"/> class with a message and a cause.</summary>
    /// <param name="message">The message that describes the failure.</param>
    /// <param name="innerException">The exception that caused the failure.</param>
    public StepFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="StepFailedException"/> class for a failed step.</summary>
    /// <param name="stepName">The name of the step that failed.</param>
    /// <param name="attempts">How many attempts the step got.</param>
    /// <param name="error">The error of the last attempt.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stepName"/> or <paramref name="error"/> is <see langword="null"/>.</exception>
    public StepFailedException(string stepName, int attempts, WorkflowError error)
        : base(CreateMessage(stepName, attempts, error))
    {
        StepName = stepName;
        Attempts = attempts;
        Error = error;
    }

    /// <summary>Gets the name of the step that failed.</summary>
    /// <value>The step's name in the journal; empty when the exception was created without one.</value>
    public string StepName { get; } = string.Empty;

    /// <summary>Gets how many attempts the step got.</summary>
    /// <value>The number of attempts, the first one included.</value>
    public int Attempts { get; }

    /// <summary>Gets the error of the step's last attempt.</summary>
    /// <value>The journaled error; <see langword="null"/> when the exception was created without one.</value>
    public WorkflowError? Error { get; }

    private static string CreateMessage(string stepName, int attempts, WorkflowError error)
    {
        ArgumentNullException.ThrowIfNull(stepName);
        ArgumentNullException.ThrowIfNull(error);
        return $"Step '{stepName}' failed after {attempts} attempt(s): {error.Type}: {error.Message}";
    }
}
