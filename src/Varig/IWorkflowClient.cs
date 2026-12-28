
namespace Varig;

/// <summary>Starts workflow runs, publishes the events they wait for, and reads their state.</summary>
/// <remarks>
/// <para>
/// The client only writes to the store. A <see cref="WorkflowEngine"/> on any instance that shares the store executes
/// the runs.
/// </para>
/// <para>
/// Varig adds a member to this interface only with a default implementation, so a class of your own that implements it,
/// such as a test double, still compiles after an update.
/// </para>
/// </remarks>
public interface IWorkflowClient
{
    /// <summary>Starts a run of a registered workflow, unless a run with the same id exists.</summary>
    /// <typeparam name="TWorkflow">The workflow to run. It must be registered with <see cref="VarigBuilder.AddWorkflow{TWorkflow}()"/>.</typeparam>
    /// <param name="workflowId">
    /// The run's id, chosen by the caller, such as an order id. Starting the same id again returns the existing run, so
    /// a caller that retries never starts a second run. It contains no <c>':'</c>, which Varig keeps for the ids of child
    /// workflows.
    /// </param>
    /// <param name="input">The run's input. Its type must be the workflow's <c>TInput</c>.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The stored run: the new one, or the existing one with the same id.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="workflowId"/> is empty or contains <c>':'</c>, or <paramref name="input"/> is not the workflow's
    /// input type.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="TWorkflow"/> is not registered, or the existing run with the same id is a run of another
    /// workflow.
    /// </exception>
    Task<WorkflowRun> StartAsync<TWorkflow>(string workflowId, object input, CancellationToken cancellationToken = default)
        where TWorkflow : Workflow;

    /// <summary>Starts a run that <see cref="IWorkflowRunFactory"/> built earlier, unless a run with the same id exists.</summary>
    /// <param name="run">
    /// The new run, as <see cref="IWorkflowRunFactory.CreateRun{TWorkflow}"/> built it. It can come from another instance,
    /// or from a message that the application serialized with System.Text.Json.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The stored run: the new one, or the existing one with the same id.</returns>
    /// <remarks>
    /// Use it to decide on a run now and start it later, for example from the application's own outbox. The run keeps
    /// the time and the trace context of the moment it was built. This instance does not need to know the run's
    /// workflow: an instance that knows it executes the run.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="run"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="run"/> is not a new run: it is not <see cref="WorkflowStatus.Pending"/>, has a lease, or has a parent.
    /// Or its id contains <c>':'</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException">The existing run with the same id is a run of another workflow.</exception>
    Task<WorkflowRun> StartRunAsync(WorkflowRun run, CancellationToken cancellationToken = default);

    /// <summary>Publishes an event to the runs that wait for it.</summary>
    /// <typeparam name="TEvent">
    /// The event's type. A wait matches the event by the type's stable name: the class name, unless
    /// <see cref="VarigBuilder.AddEvent{TEvent}(string)"/> registered another.
    /// </typeparam>
    /// <param name="correlationKey">The key that matches the event to waits, such as the id of the order it is about.</param>
    /// <param name="workflowEvent">The event. It is serialized and stored.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    /// The number of parked runs the event woke. A run that has not reached its wait yet, such as one that the event
    /// started, finds the stored event when it does, so 0 does not mean the event is lost.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="correlationKey"/> or <paramref name="workflowEvent"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <see cref="VarigBuilder.StartOnEvent{TEvent, TWorkflow}()"/> cannot start a run from
    /// <paramref name="workflowEvent"/>, as in <see cref="ReceiveEventAsync"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The workflow that <see cref="VarigBuilder.StartOnEvent{TEvent, TWorkflow}()"/> starts on the event is not
    /// registered.
    /// </exception>
    Task<int> PublishEventAsync<TEvent>(string correlationKey, TEvent workflowEvent, CancellationToken cancellationToken = default)
        where TEvent : class;

    /// <summary>
    /// Publishes an event that arrived from outside, such as a broker message, to the runs that wait for it. The
    /// correlation key comes from the event.
    /// </summary>
    /// <typeparam name="TEvent">
    /// The event's type. Its correlation key must be registered with
    /// <see cref="VarigBuilder.AddEvent{TEvent}(Func{TEvent, string})"/>.
    /// </typeparam>
    /// <param name="workflowEvent">The event. It is serialized and stored.</param>
    /// <param name="messageId">
    /// The id of the message that carried the event, or <see langword="null"/> when it has none. The same id for the
    /// same event type stores one event, so a broker that delivers a message twice wakes no run twice.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    /// The number of parked runs the event woke. 0 also when the message id was received before, or the event started the
    /// run that takes it.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="workflowEvent"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The registered correlation key of <paramref name="workflowEvent"/> is <see langword="null"/>, or the key's selector
    /// threw, which the inner exception holds. Or <see cref="VarigBuilder.StartOnEvent{TEvent, TWorkflow}()"/>
    /// cannot start a run from the event: a selector threw or returned <see langword="null"/>, the id is empty or
    /// contains <c>':'</c>, the input is not the workflow's input, or a run of another workflow has the id.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// No correlation key is registered for <typeparamref name="TEvent"/>, or the workflow that
    /// <see cref="VarigBuilder.StartOnEvent{TEvent, TWorkflow}()"/> starts on the event is not registered.
    /// </exception>
    Task<int> ReceiveEventAsync<TEvent>(TEvent workflowEvent, string? messageId, CancellationToken cancellationToken = default)
        where TEvent : class;

    /// <summary>Cancels an unfinished run and its unfinished child workflows.</summary>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="reason">
    /// Why the run is canceled, or <see langword="null"/>. The workflow reads it from
    /// <see cref="WorkflowCanceledException.Reason"/>, and the canceled run keeps it in its error.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    /// <see langword="true"/> when the run is unfinished, so the cancel reaches it; <see langword="false"/> when no run
    /// has the id or the run has finished.
    /// </returns>
    /// <remarks>
    /// <para>
    /// The store keeps the request with the run and makes a waiting run due at once. The workflow gets a
    /// <see cref="WorkflowCanceledException"/> at its next durable operation that would do new work. When the exception
    /// leaves the workflow, the undo actions of its <see cref="Compensation"/> run newest first, and the run ends as
    /// <see cref="WorkflowStatus.Canceled"/>.
    /// </para>
    /// <para>
    /// A run that executes when the cancel comes sees it when the engine renews its lease, every third of
    /// <see cref="VarigBuilder.LeaseDuration"/>, or when it waits. A step that runs at that moment runs to its end.
    /// </para>
    /// <para>
    /// The cancel also reaches every unfinished child workflow of the run, and their children. A second cancel of the
    /// same run changes nothing: the first reason stays.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="workflowId"/> is <see langword="null"/>.</exception>
    Task<bool> CancelAsync(string workflowId, string? reason = null, CancellationToken cancellationToken = default);

    /// <summary>Deletes a finished run at once, with its child runs and their journals.</summary>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns><see langword="true"/> when the run was deleted; <see langword="false"/> when no run has the id.</returns>
    /// <remarks>
    /// Use it to erase a run's input and result before <see cref="VarigBuilder.FinishedRunRetention"/> deletes them,
    /// for example when a customer asks to be forgotten. A message that the run sent and that is still in the outbox is
    /// sent and then removed. Events stay until the retention deletes them. After the delete,
    /// <see cref="StartAsync"/> with the run's id starts a new run.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="workflowId"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// The run or one of its child runs is unfinished, or the run's parent is unfinished. Cancel an unfinished run with
    /// <see cref="CancelAsync"/>, and delete it after it ends.
    /// </exception>
    Task<bool> DeleteRunAsync(string workflowId, CancellationToken cancellationToken = default);

    /// <summary>Gets a run's current state.</summary>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The run, or <see langword="null"/> when no run has the id.</returns>
    Task<WorkflowRun?> GetRunAsync(string workflowId, CancellationToken cancellationToken = default);

    /// <summary>Gets the result of a completed run.</summary>
    /// <typeparam name="TResult">The run's result type: the <c>TResult</c> of its workflow.</typeparam>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The run's result.</returns>
    /// <remarks>
    /// The store keeps the result as JSON, written with <see cref="VarigBuilder.JsonSerializerOptions"/>. This method reads
    /// it with the same settings: JSON settings of your own, such as the defaults of <c>JsonSerializer</c>, can read it
    /// wrong. Use <see cref="GetRunAsync"/> to see whether a run has completed.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="workflowId"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// No run has the id, or the run has not completed. For a failed or canceled run, the message includes its error.
    /// </exception>
    Task<TResult> GetResultAsync<TResult>(string workflowId, CancellationToken cancellationToken = default);
}
