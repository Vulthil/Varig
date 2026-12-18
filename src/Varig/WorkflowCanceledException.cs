namespace Varig;

/// <summary>Thrown into workflow code when the run was canceled with <see cref="IWorkflowClient.CancelAsync"/>.</summary>
/// <remarks>
/// <para>
/// The engine throws it at the run's first durable operation that would do new work: a step, timer, event wait, child
/// workflow or send that the journal holds no result for. Operations that the journal holds a result for replay as
/// usual, so every replay throws it at the same operation. A step that runs when the cancel comes runs to its end, and
/// the cancel comes at the next operation.
/// </para>
/// <para>
/// The engine throws it once per execution. After it, durable operations run as usual, so a <c>catch</c> can run
/// cleanup steps, and the undo actions of a <see cref="Compensation"/> run. When it leaves the workflow, the undo
/// actions that have not run yet run newest first, and the run ends as
/// <see cref="Storage.WorkflowStatus.Canceled"/>. A workflow that catches it and returns a result completes.
/// </para>
/// </remarks>
public sealed class WorkflowCanceledException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="WorkflowCanceledException"/> class.</summary>
    public WorkflowCanceledException()
        : base("The workflow run was canceled.")
    {
    }

    /// <summary>Initializes a new instance of the <see cref="WorkflowCanceledException"/> class with a message.</summary>
    /// <param name="message">The message that describes the cancel.</param>
    public WorkflowCanceledException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkflowCanceledException"/> class with a message and a cause.
    /// </summary>
    /// <param name="message">The message that describes the cancel.</param>
    /// <param name="innerException">The exception that caused the cancel.</param>
    public WorkflowCanceledException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="WorkflowCanceledException"/> class for a canceled run.
    /// </summary>
    /// <param name="workflowId">The canceled run's id.</param>
    /// <param name="reason">The reason that the cancel request gave, or <see langword="null"/>.</param>
    public WorkflowCanceledException(string workflowId, string? reason)
        : base(CreateMessage(workflowId, reason))
    {
        WorkflowId = workflowId;
        Reason = reason;
    }

    /// <summary>Gets the id of the canceled run.</summary>
    /// <value>The run's id; empty when the exception was created without one.</value>
    public string WorkflowId { get; } = string.Empty;

    /// <summary>Gets the reason that the cancel request gave.</summary>
    /// <value>The reason; <see langword="null"/> when the request gave none.</value>
    public string? Reason { get; }

    private static string CreateMessage(string workflowId, string? reason)
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        return reason is null
            ? $"Workflow run '{workflowId}' was canceled."
            : $"Workflow run '{workflowId}' was canceled: {reason}";
    }
}
