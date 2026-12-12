namespace Varig;

/// <summary>A child workflow run that a workflow started with <see cref="IWorkflowContext.StartChildAsync{TWorkflow, TResult}(string, object)"/>.</summary>
/// <typeparam name="TResult">The child workflow's result.</typeparam>
/// <remarks>
/// <para>
/// The child run executes on its own, like any run, while the parent goes on. Await <see cref="GetResultAsync"/> where
/// the parent needs the result: that wait is a durable operation of the parent under the child's name, so it parks the
/// parent until the child finishes.
/// </para>
/// <para>
/// Start several children before the first wait, and they run at the same time. A child that finishes before the
/// parent waits for it is not lost.
/// </para>
/// </remarks>
public sealed class ChildWorkflow<TResult>
{
    private readonly Func<Task<TResult>> _waitForResult;
    private Task<TResult>? _result;

    /// <summary>Initializes a new instance of the <see cref="ChildWorkflow{TResult}"/> class.</summary>
    /// <param name="name">The child's name in the parent's journal.</param>
    /// <param name="workflowId">The child run's id.</param>
    /// <param name="waitForResult">The durable wait for the child's result, which <see cref="GetResultAsync"/> starts once.</param>
    /// <remarks>
    /// Varig creates the handle. The constructor is public so that a test double of <see cref="IWorkflowContext"/> can
    /// return one.
    /// </remarks>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public ChildWorkflow(string name, string workflowId, Func<Task<TResult>> waitForResult)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(workflowId);
        ArgumentNullException.ThrowIfNull(waitForResult);
        Name = name;
        WorkflowId = workflowId;
        _waitForResult = waitForResult;
    }

    /// <summary>Gets the child's name in the parent's journal.</summary>
    /// <value>The name the parent gave when it started the child.</value>
    public string Name { get; }

    /// <summary>Gets the child run's id.</summary>
    /// <value>
    /// The parent's workflow id, <c>':'</c>, and the child's name, such as <c>order-42:provision</c>. Pass it to
    /// <see cref="IWorkflowClient.GetRunAsync"/> to read the child run.
    /// </value>
    public string WorkflowId { get; }

    /// <summary>Parks the parent until the child run finishes, and returns the child's result.</summary>
    /// <returns>
    /// The child's result. A second call returns the same task, so the wait runs once in the parent's journal.
    /// </returns>
    /// <exception cref="ChildWorkflowFailedException">The child run failed.</exception>
    public Task<TResult> GetResultAsync() => _result ??= _waitForResult();
}
