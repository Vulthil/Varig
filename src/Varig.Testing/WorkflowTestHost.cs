using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Varig.Messaging;
using Varig.Storage;

namespace Varig.Testing;

/// <summary>
/// Runs workflows in memory for a test: an <see cref="InMemoryWorkflowStore"/>, a <see cref="FakeTimeProvider"/> that
/// moves only when the test moves it, and an engine that executes runs only when the test asks.
/// </summary>
/// <remarks>
/// Each method that changes something, such as <see cref="StartAsync{TWorkflow}"/>, then executes due runs and sends due
/// messages until nothing is due. A test can therefore assert at once, and nothing runs in the background.
/// </remarks>
public sealed class WorkflowTestHost : IAsyncDisposable
{
    // A run that becomes due again at once forever, such as a step that retries without delay and never stops, would
    // make RunUntilIdleAsync spin; the test fails with an exception instead.
    private const int MaxExecutions = 1000;

    private readonly ServiceProvider _services;
    private readonly WorkflowEngine _engine;
    private readonly InMemoryWorkflowStore _store;
    private readonly JsonSerializerOptions _serializerOptions;

    private WorkflowTestHost(
        ServiceProvider services,
        FakeTimeProvider timeProvider,
        InMemoryWorkflowStore store,
        JsonSerializerOptions serializerOptions)
    {
        _services = services;
        _engine = services.GetRequiredService<WorkflowEngine>();
        _serializerOptions = serializerOptions;
        TimeProvider = timeProvider;
        _store = store;
        Client = services.GetRequiredService<IWorkflowClient>();
    }

    /// <summary>Gets the clock the engine reads. It moves only when the test moves it.</summary>
    /// <value>The fake clock.</value>
    public FakeTimeProvider TimeProvider { get; }

    /// <summary>Gets the client, to start runs or publish events without executing them.</summary>
    /// <value>The workflow client.</value>
    public IWorkflowClient Client { get; }

    /// <summary>Gets the messages that runs sent with <see cref="IWorkflowContext.SendAsync{TMessage}"/>, oldest first.</summary>
    /// <value>The messages the outbox handed to the host's transport.</value>
    /// <exception cref="InvalidOperationException">The test registered its own <see cref="IMessageTransport"/>.</exception>
    public IReadOnlyList<OutgoingMessage> SentMessages =>
        (_services.GetRequiredService<IMessageTransport>() as RecordingMessageTransport)?.GetSentMessages()
        ?? throw new InvalidOperationException(
            "The test registered its own IMessageTransport, so the host does not record the sent messages.");

    /// <summary>Gets the services, to resolve the fakes the workflows use.</summary>
    /// <value>The host's service provider.</value>
    public IServiceProvider Services => _services;

    /// <summary>Creates a host with the workflows that <paramref name="configureVarig"/> registers.</summary>
    /// <param name="configureVarig">Registers workflows and events, as in <see cref="VarigServiceCollectionExtensions.AddVarig"/>.</param>
    /// <returns>The host. Dispose it at the end of the test.</returns>
    public static WorkflowTestHost Create(Action<VarigBuilder> configureVarig) =>
        Create(configureVarig, static _ => { });

    /// <summary>Creates a host with the workflows that <paramref name="configureVarig"/> registers and the services they use.</summary>
    /// <param name="configureVarig">Registers workflows and events, as in <see cref="VarigServiceCollectionExtensions.AddVarig"/>.</param>
    /// <param name="configureServices">
    /// Registers the services the workflows take, typically fakes. An <see cref="IMessageTransport"/> registered here
    /// replaces the one that records <see cref="SentMessages"/>.
    /// </param>
    /// <returns>The host. Dispose it at the end of the test.</returns>
    public static WorkflowTestHost Create(Action<VarigBuilder> configureVarig, Action<IServiceCollection> configureServices)
    {
        ArgumentNullException.ThrowIfNull(configureVarig);
        ArgumentNullException.ThrowIfNull(configureServices);
        var timeProvider = new FakeTimeProvider();
        var store = new InMemoryWorkflowStore();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(timeProvider);
        services.AddSingleton<IWorkflowStore>(store);
        configureServices(services);
        services.TryAddSingleton<IMessageTransport, RecordingMessageTransport>();

        JsonSerializerOptions? serializerOptions = null;
        services.AddVarig(varig =>
        {
            configureVarig(varig);
            serializerOptions = varig.JsonSerializerOptions;
        });

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        return new WorkflowTestHost(provider, timeProvider, store, serializerOptions!);
    }

    /// <summary>Starts a run, then executes due runs until no run is due.</summary>
    /// <typeparam name="TWorkflow">The workflow to run.</typeparam>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="input">The run's input.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The run as it is after the executions: completed, failed, or parked.</returns>
    public async Task<WorkflowRun> StartAsync<TWorkflow>(
        string workflowId,
        object input,
        CancellationToken cancellationToken = default)
        where TWorkflow : class
    {
        await Client.StartAsync<TWorkflow>(workflowId, input, cancellationToken).ConfigureAwait(false);
        await RunUntilIdleAsync(cancellationToken).ConfigureAwait(false);
        return await GetRunAsync(workflowId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts a run on an earlier version of the workflow, then executes due runs until no run is due. Use it to test the
    /// path that parked runs of that version still take.
    /// </summary>
    /// <typeparam name="TWorkflow">The workflow to run.</typeparam>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="input">The run's input.</param>
    /// <param name="workflowVersion">
    /// The version the run starts on, which <see cref="IWorkflowContext.WorkflowVersion"/> returns. A version that the
    /// workflow's <see cref="WorkflowVersionAttribute"/> does not support parks the run, as it does in production.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The run as it is after the executions: completed, failed, or parked.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="workflowVersion"/> is less than 1.</exception>
    public async Task<WorkflowRun> StartOnVersionAsync<TWorkflow>(
        string workflowId,
        object input,
        int workflowVersion,
        CancellationToken cancellationToken = default)
        where TWorkflow : class
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workflowVersion, 1);
        var run = Services.GetRequiredService<IWorkflowRunFactory>().CreateRun<TWorkflow>(workflowId, input)
            with { WorkflowVersion = workflowVersion };
        await Client.StartRunAsync(run, cancellationToken).ConfigureAwait(false);
        await RunUntilIdleAsync(cancellationToken).ConfigureAwait(false);
        return await GetRunAsync(workflowId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Publishes an event, then executes due runs until no run is due.</summary>
    /// <typeparam name="TEvent">The event's type.</typeparam>
    /// <param name="correlationKey">The key that matches the event to waits.</param>
    /// <param name="workflowEvent">The event.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The number of parked runs the event woke.</returns>
    public async Task<int> PublishEventAsync<TEvent>(
        string correlationKey,
        TEvent workflowEvent,
        CancellationToken cancellationToken = default)
        where TEvent : class
    {
        var woken = await Client.PublishEventAsync(correlationKey, workflowEvent, cancellationToken).ConfigureAwait(false);
        await RunUntilIdleAsync(cancellationToken).ConfigureAwait(false);
        return woken;
    }

    /// <summary>
    /// Receives an event from a message broker, as a transport's consumer does, then executes due runs until no run is due.
    /// </summary>
    /// <typeparam name="TEvent">The event's type. Its correlation key comes from its registration in <c>AddVarig</c>.</typeparam>
    /// <param name="workflowEvent">The event.</param>
    /// <param name="messageId">
    /// The broker's id of the message, so a second delivery of it stores no second event; <see langword="null"/> when the
    /// message has no id.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The number of parked runs the event woke.</returns>
    /// <exception cref="ArgumentException">
    /// The event's correlation key is <see langword="null"/>, or the key's selector threw, as a transport's consumer sees
    /// for a malformed event.
    /// </exception>
    /// <exception cref="InvalidOperationException">No correlation key is registered for <typeparamref name="TEvent"/>.</exception>
    public async Task<int> ReceiveEventAsync<TEvent>(
        TEvent workflowEvent,
        string? messageId,
        CancellationToken cancellationToken = default)
        where TEvent : class
    {
        var woken = await Client.ReceiveEventAsync(workflowEvent, messageId, cancellationToken).ConfigureAwait(false);
        await RunUntilIdleAsync(cancellationToken).ConfigureAwait(false);
        return woken;
    }

    /// <summary>Cancels a run and its child workflows, then executes due runs until no run is due.</summary>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="reason">Why the run is canceled, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    /// <see langword="true"/> when the run was unfinished, so the cancel reached it; <see langword="false"/> when no run
    /// has the id or the run had finished.
    /// </returns>
    public async Task<bool> CancelAsync(
        string workflowId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var canceled = await Client.CancelAsync(workflowId, reason, cancellationToken).ConfigureAwait(false);
        await RunUntilIdleAsync(cancellationToken).ConfigureAwait(false);
        return canceled;
    }

    /// <summary>Moves the clock forward, then executes due runs until no run is due.</summary>
    /// <param name="duration">How far to move the clock.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when no run is due.</returns>
    public Task AdvanceTimeAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        TimeProvider.Advance(duration);
        return RunUntilIdleAsync(cancellationToken);
    }

    /// <summary>Executes due runs, one at a time, and sends due messages, until nothing is due.</summary>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when no run and no message is due.</returns>
    /// <exception cref="InvalidOperationException">The runs did not become idle after 1000 executions.</exception>
    public async Task RunUntilIdleAsync(CancellationToken cancellationToken = default)
    {
        for (var execution = 0; execution < MaxExecutions; execution++)
        {
            var executed = await _engine.ExecuteDueRunsAsync(1, cancellationToken).ConfigureAwait(false);
            var sent = await _engine.SendDueMessagesAsync(MaxExecutions, cancellationToken).ConfigureAwait(false);
            if (executed == 0 && sent == 0)
            {
                return;
            }
        }

        throw new InvalidOperationException(
            $"The runs were still due after {MaxExecutions} executions. A run that becomes due again at once never parks.");
    }

    /// <summary>Gets a run's current state.</summary>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The run.</returns>
    /// <exception cref="InvalidOperationException">No run has the id.</exception>
    public async Task<WorkflowRun> GetRunAsync(string workflowId, CancellationToken cancellationToken = default) =>
        await Client.GetRunAsync(workflowId, cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException($"No workflow run has the id '{workflowId}'.");

    /// <summary>Gets the journal of a run: one entry per operation name, with its status, attempt number and result.</summary>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The run's journal entries; empty when no run has the id or the run has done no durable operation yet.</returns>
    public Task<IReadOnlyList<JournalEntry>> GetJournalAsync(string workflowId, CancellationToken cancellationToken = default) =>
        ((IWorkflowStore)_store).GetJournalAsync(workflowId, cancellationToken);

    /// <summary>Gets the result of a completed run.</summary>
    /// <typeparam name="TResult">The workflow's result type.</typeparam>
    /// <param name="workflowId">The run's id.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The run's result.</returns>
    /// <exception cref="InvalidOperationException">No run has the id, or the run has not completed.</exception>
    public async Task<TResult> GetResultAsync<TResult>(string workflowId, CancellationToken cancellationToken = default)
    {
        var run = await GetRunAsync(workflowId, cancellationToken).ConfigureAwait(false);
        if (run is not { Status: WorkflowStatus.Completed, Result: { } result })
        {
            var error = run.Error is { } failure ? $" {failure.Type}: {failure.Message}" : string.Empty;
            throw new InvalidOperationException($"Workflow run '{workflowId}' is {run.Status}, not Completed.{error}");
        }

        return JsonSerializer.Deserialize<TResult>(result, _serializerOptions)!;
    }

    /// <summary>
    /// Makes the next save of an operation's journal entry crash, as if the instance that executes the run crashed. The
    /// run then resumes from its journal, like after a real crash.
    /// </summary>
    /// <param name="operationName">The name of the step, timer, or event wait whose next save crashes.</param>
    /// <param name="point">Whether the crash happens before or after the entry is saved.</param>
    public void SimulateCrash(string operationName, CrashPoint point) => _store.SimulateCrash(operationName, point);

    /// <summary>Disposes the host's services.</summary>
    /// <returns>A task that completes when the services are disposed.</returns>
    public ValueTask DisposeAsync() => _services.DisposeAsync();
}
