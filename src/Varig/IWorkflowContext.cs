namespace Varig;

/// <summary>
/// The engine's handle to one workflow run. Every durable operation a workflow performs goes through it.
/// </summary>
/// <remarks>
/// <para>
/// Each durable operation has a name that identifies it in the run's journal, so the same operation is found again on
/// every replay. A name is unique within a run, stays the same when the code around it changes, and does not contain
/// <c>':'</c>. Renaming an operation while runs are parked makes those runs treat it as a new operation.
/// </para>
/// <para>
/// <see cref="WorkflowContextExtensions"/> adds overloads that take an enum member as the name.
/// </para>
/// </remarks>
public interface IWorkflowContext
{
    /// <summary>Gets the id of the run, which the caller chose when it started the run.</summary>
    /// <value>The workflow id.</value>
    string WorkflowId { get; }

    /// <summary>Gets the version of the workflow that the run started on. It stays the same for the run's whole life.</summary>
    /// <value>
    /// The <see cref="WorkflowVersionAttribute.Version"/> the workflow had when the run was created; 1 for a workflow
    /// without the attribute. Branch on it to keep the path of older runs when you change the workflow: see
    /// <see cref="WorkflowVersionAttribute"/>.
    /// </value>
    int WorkflowVersion { get; }

    /// <summary>Gets the run's current time, which is the same on every replay.</summary>
    /// <value>
    /// The time the run started or last completed a durable operation, whichever is later. Use it instead of
    /// <see cref="DateTimeOffset.UtcNow"/> in workflow code, which would return a different value on each replay.
    /// </value>
    DateTimeOffset Now { get; }

    /// <summary>Runs a step that returns a result, or returns its journaled result when the step has completed.</summary>
    /// <typeparam name="TResult">The step's result. It is serialized and journaled.</typeparam>
    /// <param name="name">The step's name in the journal.</param>
    /// <param name="action">
    /// The step's work. It runs at least once and, after a crash, possibly more than once, so it passes
    /// <see cref="StepContext.IdempotencyKey"/> to the systems it changes.
    /// </param>
    /// <param name="retryPolicy">How to retry the step when it throws; <see langword="null"/> uses the engine's default.</param>
    /// <returns>The step's result.</returns>
    /// <exception cref="StepFailedException">The step failed and its retry policy allows no more attempts.</exception>
    Task<TResult> StepAsync<TResult>(string name, Func<StepContext, Task<TResult>> action, RetryPolicy? retryPolicy);

    /// <summary>
    /// Runs a step that returns a result with the engine's default retry policy, or returns its journaled result when
    /// the step has completed.
    /// </summary>
    /// <typeparam name="TResult">The step's result. It is serialized and journaled.</typeparam>
    /// <param name="name">The step's name in the journal.</param>
    /// <param name="action">
    /// The step's work. It runs at least once and, after a crash, possibly more than once, so it passes
    /// <see cref="StepContext.IdempotencyKey"/> to the systems it changes.
    /// </param>
    /// <returns>The step's result.</returns>
    /// <exception cref="StepFailedException">The step failed and its retry policy allows no more attempts.</exception>
    Task<TResult> StepAsync<TResult>(string name, Func<StepContext, Task<TResult>> action) =>
        StepAsync(name, action, retryPolicy: null);

    /// <summary>Runs a step that returns no result, or returns at once when the step has completed.</summary>
    /// <param name="name">The step's name in the journal.</param>
    /// <param name="action">
    /// The step's work. It runs at least once and, after a crash, possibly more than once, so it passes
    /// <see cref="StepContext.IdempotencyKey"/> to the systems it changes.
    /// </param>
    /// <param name="retryPolicy">How to retry the step when it throws; <see langword="null"/> uses the engine's default.</param>
    /// <returns>A task that completes when the step has completed.</returns>
    /// <exception cref="StepFailedException">The step failed and its retry policy allows no more attempts.</exception>
    Task StepAsync(string name, Func<StepContext, Task> action, RetryPolicy? retryPolicy);

    /// <summary>
    /// Runs a step that returns no result with the engine's default retry policy, or returns at once when the step has
    /// completed.
    /// </summary>
    /// <param name="name">The step's name in the journal.</param>
    /// <param name="action">
    /// The step's work. It runs at least once and, after a crash, possibly more than once, so it passes
    /// <see cref="StepContext.IdempotencyKey"/> to the systems it changes.
    /// </param>
    /// <returns>A task that completes when the step has completed.</returns>
    /// <exception cref="StepFailedException">The step failed and its retry policy allows no more attempts.</exception>
    Task StepAsync(string name, Func<StepContext, Task> action) => StepAsync(name, action, retryPolicy: null);

    /// <summary>Parks the run in the store until the duration has passed. Nothing is held in memory meanwhile.</summary>
    /// <param name="name">The timer's name in the journal.</param>
    /// <param name="duration">How long to wait, counted from the first time the run reaches the timer.</param>
    /// <returns>A task that completes when the timer is due.</returns>
    Task SleepAsync(string name, TimeSpan duration);

    /// <summary>Parks the run until an event of type <typeparamref name="TEvent"/> with the correlation key arrives.</summary>
    /// <typeparam name="TEvent">
    /// The event's type. The wait matches events by the type's stable name: the class name, unless
    /// <see cref="VarigBuilder.AddEvent{TEvent}(string)"/> registered another.
    /// </typeparam>
    /// <param name="name">The wait's name in the journal.</param>
    /// <param name="correlationKey">
    /// The key that matches the event to this wait, such as the id of the order the event is about. An event that
    /// arrived after the run started and before it reached the wait also matches, so a reply that beats the wait is
    /// not lost. Each event satisfies at most one wait of a run.
    /// </param>
    /// <param name="timeout">How long to wait, counted from the first time the run reaches the wait.</param>
    /// <returns>The event, or <see langword="null"/> when the timeout passed first.</returns>
    Task<TEvent?> WaitForEventAsync<TEvent>(string name, string correlationKey, TimeSpan timeout)
        where TEvent : class;
}
