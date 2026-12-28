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
/// <para>
/// Varig adds a member to this interface only with a default implementation, so a class of your own that implements it,
/// such as a test double, still compiles after an update.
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
    /// <param name="timeout">
    /// How long to wait, counted from the first time the run reaches the wait. With <see cref="TimeSpan.Zero"/>, the
    /// wait takes an event that is already stored, or returns <see langword="null"/> at once.
    /// </param>
    /// <returns>The event, or <see langword="null"/> when the timeout passed first.</returns>
    Task<TEvent?> WaitForEventAsync<TEvent>(string name, string correlationKey, TimeSpan timeout)
        where TEvent : class;

    /// <summary>Parks the run until any one of the expected events arrives.</summary>
    /// <param name="name">The wait's name in the journal.</param>
    /// <param name="events">
    /// The events to wait for, each made with <see cref="ExpectedEvent.Of{TEvent}(string)"/>. Two of them can have the
    /// same type with another correlation key.
    /// </param>
    /// <param name="timeout">
    /// How long to wait, counted from the first time the run reaches the wait. With <see cref="TimeSpan.Zero"/>, the
    /// wait takes an event that is already stored, or returns <see langword="null"/> at once.
    /// </param>
    /// <returns>
    /// The event, as an instance of its own type, or <see langword="null"/> when the timeout passed first. A
    /// <see langword="switch"/> on the type tells the events apart.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="events"/> is empty, or two event types in it have the same event name.
    /// </exception>
    /// <remarks>
    /// <para>
    /// The run takes one event: the one that was published first, when more than one arrived before the wait. The others
    /// stay stored, so a later wait of the run can take them. An event matches as in
    /// <see cref="WaitForEventAsync{TEvent}(string, string, TimeSpan)"/>.
    /// </para>
    /// <para>
    /// The journal keeps the event's name with the event, so a replay finds its type. Register the old name with
    /// <see cref="VarigBuilder.AddEvent{TEvent}(string)"/> when you rename an event class. To change a wait from or to
    /// <see cref="WaitForEventAsync{TEvent}(string, string, TimeSpan)"/>, or to remove an event from it, give the
    /// workflow a new version (<see cref="WorkflowVersionAttribute"/>): keep the old wait for the older runs, and give
    /// the new wait a new name.
    /// </para>
    /// <para>The default implementation throws <see cref="NotSupportedException"/>.</para>
    /// </remarks>
    Task<object?> WaitForAnyEventAsync(string name, IReadOnlyList<ExpectedEvent> events, TimeSpan timeout) =>
        throw new NotSupportedException($"'{GetType()}' does not implement {nameof(WaitForAnyEventAsync)}.");

    /// <summary>Sends a message through the outbox, or does nothing on replay because the message was sent.</summary>
    /// <typeparam name="TMessage">
    /// The message type, registered with <see cref="VarigBuilder.AddMessage{TMessage}()"/>. The outbox stores the type's
    /// registered name, so a relay on any instance knows the type.
    /// </typeparam>
    /// <param name="name">The send's name in the journal.</param>
    /// <param name="message">The message. It is serialized and stored in the outbox.</param>
    /// <returns>A task that completes when the message is in the outbox, not when the transport has it.</returns>
    /// <remarks>
    /// <para>
    /// The store saves the message in the same transaction as the send's journal entry. A relay then hands it to the
    /// registered <see cref="Messaging.IMessageTransport"/>, and tries again after a failure, so the message is never
    /// lost. A message can reach the transport more than once; its id, <c>{WorkflowId}:{name}</c>, lets the consumer
    /// drop a second delivery.
    /// </para>
    /// <para>The relay sends each message on its own, so two messages of a run can arrive in another order.</para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="TMessage"/> is not registered.</exception>
    Task SendAsync<TMessage>(string name, TMessage message)
        where TMessage : class;

    /// <summary>
    /// Starts a child workflow run without waiting for its result, or returns the started child on replay.
    /// </summary>
    /// <typeparam name="TWorkflow">The child's workflow class, registered with <see cref="VarigBuilder.AddWorkflow{TWorkflow}()"/>.</typeparam>
    /// <typeparam name="TResult">The child workflow's result type.</typeparam>
    /// <param name="name">The child's name in the journal. The start and the later wait for the result share it.</param>
    /// <param name="input">The child's input. It is serialized and stored with the child run.</param>
    /// <returns>The child run. Await <see cref="ChildWorkflow{TResult}.GetResultAsync"/> where the result is needed.</returns>
    /// <remarks>
    /// <para>
    /// The child run's id is this run's id, <c>':'</c>, and <paramref name="name"/>, so a replay finds the same child
    /// and never starts a second one. The child executes on its own, like a run that a caller started, on the version
    /// its workflow class has when the child starts.
    /// </para>
    /// <para>
    /// Start several children before the first wait, and they run at the same time. To run one child and wait for it,
    /// call <see cref="RunChildAsync{TWorkflow, TResult}(string, object)"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="input"/> is not the input type of <typeparamref name="TWorkflow"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="TWorkflow"/> is not registered, its result type is not <typeparamref name="TResult"/>, or
    /// the store holds a run with the child's id that is not a child of this run.
    /// </exception>
    Task<ChildWorkflow<TResult>> StartChildAsync<TWorkflow, TResult>(string name, object input)
        where TWorkflow : Workflow;

    /// <summary>
    /// Starts a child workflow run and parks until it finishes, or returns the child's journaled result on replay.
    /// </summary>
    /// <typeparam name="TWorkflow">The child's workflow class, registered with <see cref="VarigBuilder.AddWorkflow{TWorkflow}()"/>.</typeparam>
    /// <typeparam name="TResult">The child workflow's result type.</typeparam>
    /// <param name="name">The child's name in the journal.</param>
    /// <param name="input">The child's input. It is serialized and stored with the child run.</param>
    /// <returns>The child's result.</returns>
    /// <remarks>
    /// It is <see cref="StartChildAsync{TWorkflow, TResult}(string, object)"/> followed by
    /// <see cref="ChildWorkflow{TResult}.GetResultAsync"/>.
    /// </remarks>
    /// <exception cref="ChildWorkflowFailedException">The child run failed.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="input"/> is not the input type of <typeparamref name="TWorkflow"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="TWorkflow"/> is not registered, its result type is not <typeparamref name="TResult"/>, or
    /// the store holds a run with the child's id that is not a child of this run.
    /// </exception>
    async Task<TResult> RunChildAsync<TWorkflow, TResult>(string name, object input)
        where TWorkflow : Workflow
    {
        var child = await StartChildAsync<TWorkflow, TResult>(name, input).ConfigureAwait(false);
        return await child.GetResultAsync().ConfigureAwait(false);
    }
}
