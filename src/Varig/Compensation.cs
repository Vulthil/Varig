using Varig.Runtime;

namespace Varig;

/// <summary>
/// The undo actions of a run's completed steps, which undo those steps when a later step fails for good.
/// </summary>
/// <remarks>
/// <para>
/// Add an undo action right after the step it undoes completes. <see cref="CompensateAsync"/> runs the undo actions added
/// so far, newest first. Each one runs as a step under its own name: it runs at least once, gets its own
/// <see cref="StepContext.IdempotencyKey"/>, retries by its retry policy, and is journaled, so a replay or a crash during
/// compensation never runs a completed undo action again.
/// </para>
/// <para>
/// When an exception leaves <see cref="Workflow{TInput, TResult}.RunAsync"/>, Varig runs the undo actions that have not
/// run yet, newest first, and then fails the run. A workflow that catches the failure and completes runs no undo action
/// unless it calls <see cref="CompensateAsync"/>.
/// </para>
/// <para>
/// Where the steps so far become final, such as after the provisioning system confirms a service, call
/// <see cref="Clear"/>: a step that fails later then undoes nothing that came before.
/// </para>
/// <para>
/// When an undo action fails for good, the other undo actions still run, and then a
/// <see cref="CompensationFailedException"/> lists each failed undo action.
/// </para>
/// <para>
/// The undo actions are kept in memory, and every replay adds them again as the workflow code runs. Call
/// <see cref="Add(string, Func{StepContext, Task}, RetryPolicy?)"/> in workflow code, never inside a step: a completed
/// step does not run again on a replay, so it would not add its undo action again. To undo a step that can fail after
/// it has changed something, add the undo action before the step, and let the undo action handle the case where there
/// is nothing to undo.
/// </para>
/// <para>
/// A run can have more than one <see cref="Compensation"/>. <see cref="CompensateAsync"/> runs the undo actions of its
/// own <see cref="Compensation"/> only; a failing run runs those of every <see cref="Compensation"/>, newest first.
/// </para>
/// </remarks>
public sealed class Compensation
{
    private readonly UndoActionList _undoActions;

    /// <summary>Initializes a new instance of the <see cref="Compensation"/> class for a run.</summary>
    /// <param name="context">The run's context, which runs the undo actions.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public Compensation(IWorkflowContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _undoActions = context is WorkflowContext runContext ? runContext.UndoActions : new UndoActionList(context);
    }

    /// <summary>Adds an undo action that runs with the engine's default retry policy.</summary>
    /// <param name="name">
    /// The undo action's name in the journal. Like the name of any durable operation, it is unique within the run and
    /// does not contain <c>':'</c>.
    /// </param>
    /// <param name="undo">
    /// The work that undoes a step. It runs at least once and, after a crash, possibly more than once, so it passes
    /// <see cref="StepContext.IdempotencyKey"/> to the systems it changes.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="undo"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or contains <c>':'</c>.</exception>
    /// <exception cref="InvalidOperationException">Another durable operation of the run already has the name.</exception>
    public void Add(string name, Func<StepContext, Task> undo) => Add(name, undo, retryPolicy: null);

    /// <summary>Adds an undo action.</summary>
    /// <param name="name">
    /// The undo action's name in the journal. Like the name of any durable operation, it is unique within the run and
    /// does not contain <c>':'</c>.
    /// </param>
    /// <param name="undo">
    /// The work that undoes a step. It runs at least once and, after a crash, possibly more than once, so it passes
    /// <see cref="StepContext.IdempotencyKey"/> to the systems it changes.
    /// </param>
    /// <param name="retryPolicy">How to retry the undo action when it throws; <see langword="null"/> uses the engine's default.</param>
    /// <exception cref="ArgumentNullException"><paramref name="undo"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or contains <c>':'</c>.</exception>
    /// <exception cref="InvalidOperationException">Another durable operation of the run already has the name.</exception>
    public void Add(string name, Func<StepContext, Task> undo, RetryPolicy? retryPolicy)
    {
        ArgumentNullException.ThrowIfNull(undo);
        _undoActions.Add(new UndoAction(this, name, undo, retryPolicy));
    }

    /// <summary>Adds an undo action named by an enum member that runs with the engine's default retry policy.</summary>
    /// <param name="name">The enum member that names the undo action, as in <see cref="WorkflowContextExtensions"/>.</param>
    /// <param name="undo">The work that undoes a step.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="undo"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <exception cref="InvalidOperationException">Another durable operation of the run already has the name.</exception>
    public void Add(Enum name, Func<StepContext, Task> undo) =>
        Add(WorkflowContextExtensions.GetName(name), undo, retryPolicy: null);

    /// <summary>Adds an undo action named by an enum member.</summary>
    /// <param name="name">The enum member that names the undo action, as in <see cref="WorkflowContextExtensions"/>.</param>
    /// <param name="undo">The work that undoes a step.</param>
    /// <param name="retryPolicy">How to retry the undo action when it throws; <see langword="null"/> uses the engine's default.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="undo"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a defined member of its enum.</exception>
    /// <exception cref="InvalidOperationException">Another durable operation of the run already has the name.</exception>
    public void Add(Enum name, Func<StepContext, Task> undo, RetryPolicy? retryPolicy) =>
        Add(WorkflowContextExtensions.GetName(name), undo, retryPolicy);

    /// <summary>
    /// Runs the undo actions added so far that have not run yet, newest first, and removes them, so a failing run does
    /// not run them again.
    /// </summary>
    /// <returns>A task that completes when every undo action has completed or failed for good.</returns>
    /// <exception cref="CompensationFailedException">
    /// One or more undo actions failed for good. The other undo actions have run.
    /// </exception>
    public Task CompensateAsync() => _undoActions.RunAsync(owner: this, cause: null);

    /// <summary>
    /// Removes the undo actions added so far that have not run yet, so neither <see cref="CompensateAsync"/> nor a
    /// failing run runs them.
    /// </summary>
    /// <remarks>
    /// Call it where the steps so far become final. The names of the removed undo actions stay taken, so no other
    /// operation of the run can use them.
    /// </remarks>
    public void Clear() => _undoActions.Remove(owner: this);
}
