namespace Varig;

/// <summary>Thrown into workflow code when a child workflow run that the workflow waits for has failed or was canceled.</summary>
/// <remarks>
/// <para>
/// The child's failure is journaled in the parent, so every replay throws this exception again at the same wait.
/// A canceled child's <see cref="Error"/> has the type of <see cref="WorkflowCanceledException"/>.
/// </para>
/// <para>
/// Catch it in the parent to go on without the child's result, or to undo the parent's completed steps with
/// <see cref="Compensation.CompensateAsync"/>. An uncaught one fails the parent run like any other exception.
/// </para>
/// </remarks>
public sealed class ChildWorkflowFailedException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="ChildWorkflowFailedException"/> class.</summary>
    public ChildWorkflowFailedException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ChildWorkflowFailedException"/> class with a message.</summary>
    /// <param name="message">The message that describes the failure.</param>
    public ChildWorkflowFailedException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ChildWorkflowFailedException"/> class with a message and a cause.
    /// </summary>
    /// <param name="message">The message that describes the failure.</param>
    /// <param name="innerException">The exception that caused the failure.</param>
    public ChildWorkflowFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ChildWorkflowFailedException"/> class for a failed child run.</summary>
    /// <param name="childName">The child's name in the parent's journal.</param>
    /// <param name="childWorkflowId">The child run's id.</param>
    /// <param name="error">The error that failed the child run.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public ChildWorkflowFailedException(string childName, string childWorkflowId, WorkflowError error)
        : base(CreateMessage(childName, childWorkflowId, error))
    {
        ChildName = childName;
        ChildWorkflowId = childWorkflowId;
        Error = error;
    }

    /// <summary>Gets the child's name in the parent's journal.</summary>
    /// <value>The name the parent gave the child; empty when the exception was created without one.</value>
    public string ChildName { get; } = string.Empty;

    /// <summary>Gets the id of the child run that failed.</summary>
    /// <value>The child run's id; empty when the exception was created without one.</value>
    public string ChildWorkflowId { get; } = string.Empty;

    /// <summary>Gets the error that failed the child run.</summary>
    /// <value>The child run's error; <see langword="null"/> when the exception was created without one.</value>
    public WorkflowError? Error { get; }

    private static string CreateMessage(string childName, string childWorkflowId, WorkflowError error)
    {
        ArgumentNullException.ThrowIfNull(childName);
        ArgumentNullException.ThrowIfNull(childWorkflowId);
        ArgumentNullException.ThrowIfNull(error);
        return $"Child workflow '{childName}' (run '{childWorkflowId}') failed: {error.Type}: {error.Message}";
    }
}
