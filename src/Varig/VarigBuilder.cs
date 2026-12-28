using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Varig.Runtime;

namespace Varig;

/// <summary>Registers workflows, events and messages, and configures the engine, inside <see cref="VarigServiceCollectionExtensions.AddVarig"/>.</summary>
/// <remarks>
/// The store saves the name of each run's workflow, of each event type and of each message type, and a parked run or an
/// outbox message finds its type by that name. The name is the class name by default. Renaming a class while runs are parked breaks those runs, so keep the old
/// name with the overloads that take a name.
/// </remarks>
public sealed class VarigBuilder
{
    private readonly VarigOptions _options;

    internal VarigBuilder(IServiceCollection services, VarigOptions options)
    {
        Services = services;
        _options = options;
    }

    /// <summary>Gets the service collection, so a storage provider can register its <see cref="Storage.IWorkflowStore"/>.</summary>
    /// <value>The services that <see cref="VarigServiceCollectionExtensions.AddVarig"/> was called on.</value>
    public IServiceCollection Services { get; }

    /// <summary>Gets the options that serialize inputs, results, step results, and events.</summary>
    /// <value>Options with the web defaults. Change them before the first run starts; stored JSON must stay readable.</value>
    public JsonSerializerOptions JsonSerializerOptions => _options.JsonSerializerOptions;

    /// <summary>Gets or sets the retry policy of a step that passes none.</summary>
    /// <value><see cref="RetryPolicy.None"/> by default: a step that throws fails at once.</value>
    /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
    public RetryPolicy DefaultRetryPolicy
    {
        get => _options.DefaultRetryPolicy;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _options.DefaultRetryPolicy = value;
        }
    }

    /// <summary>Gets or sets how long an instance holds a run it executes before another instance can take it over.</summary>
    /// <value>
    /// Five minutes by default. While a run executes, the engine renews its lease every third of this duration, so a
    /// step can run longer than the lease. When the engine cannot renew the lease before it expires, it cancels the
    /// step's <see cref="StepContext.CancellationToken"/> and stops the run. A shorter lease lets another instance
    /// resume the runs of a crashed instance sooner.
    /// </value>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than one second.</exception>
    public TimeSpan LeaseDuration
    {
        get => _options.LeaseDuration;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.FromSeconds(1));
            _options.LeaseDuration = value;
        }
    }

    /// <summary>Gets or sets whether this process executes runs in the background.</summary>
    /// <value>
    /// <see langword="true"/> by default: when the application runs as a .NET host, a background worker leases due runs
    /// and executes them. Set it to <see langword="false"/> in a process that only starts runs and publishes events, or
    /// that calls <see cref="WorkflowEngine.ExecuteDueRunsAsync"/> itself.
    /// </value>
    public bool WorkerEnabled
    {
        get => _options.WorkerEnabled;
        set => _options.WorkerEnabled = value;
    }

    /// <summary>Gets or sets how long the worker waits before it looks for due runs again after it found too few.</summary>
    /// <value>
    /// One second by default. It is the longest delay before the worker starts a run that became due, such as a run
    /// that an event woke or a run whose timer came due. A shorter interval queries the store more often. A storage
    /// provider with an <see cref="Storage.IDueRunSignal"/>, such as Varig.Npgsql, wakes the worker at once for a new
    /// run, an event that wakes a run, and a released lease, so the interval then delays mainly the runs whose timers
    /// came due.
    /// </value>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public TimeSpan PollingInterval
    {
        get => _options.PollingInterval;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _options.PollingInterval = value;
        }
    }

    /// <summary>Gets or sets the most runs the worker of this process executes at the same time.</summary>
    /// <value>
    /// 10 by default. The worker leases a run only when it can start it at once, so a leased run never waits for a free
    /// slot while its lease runs out.
    /// </value>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public int MaxConcurrentRuns
    {
        get => _options.MaxConcurrentRuns;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _options.MaxConcurrentRuns = value;
        }
    }

    /// <summary>Gets or sets how long the store keeps a finished run before the worker deletes it.</summary>
    /// <value>
    /// 30 days by default; <see langword="null"/> keeps finished runs forever. About once an hour, the worker deletes the
    /// runs that finished longer ago, with their journals, and the events that no unfinished run can still match. It
    /// keeps a finished child run while its parent is unfinished. After a run is deleted,
    /// <see cref="IWorkflowClient.StartAsync"/> with its id starts a new run, and a broker message that is delivered
    /// again is no longer recognized as a duplicate.
    /// </value>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public TimeSpan? FinishedRunRetention
    {
        get => _options.FinishedRunRetention;
        set
        {
            if (value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "The retention must be positive, or null to keep finished runs forever.");
            }

            _options.FinishedRunRetention = value;
        }
    }

    /// <summary>Registers a workflow under its class name.</summary>
    /// <typeparam name="TWorkflow">The workflow, a class that derives from <see cref="Workflow{TInput, TResult}"/>.</typeparam>
    /// <returns>This builder, to chain registrations.</returns>
    /// <exception cref="ArgumentException"><typeparamref name="TWorkflow"/> is abstract.</exception>
    /// <exception cref="InvalidOperationException">Another workflow is registered under the same name.</exception>
    public VarigBuilder AddWorkflow<TWorkflow>()
        where TWorkflow : Workflow => AddWorkflow<TWorkflow>(typeof(TWorkflow).Name);

    /// <summary>Registers a workflow under a name of your choice, for example to keep the name after a class rename.</summary>
    /// <typeparam name="TWorkflow">The workflow, a class that derives from <see cref="Workflow{TInput, TResult}"/>.</typeparam>
    /// <param name="name">The name the store saves with each run of the workflow.</param>
    /// <returns>This builder, to chain registrations.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty, or <typeparamref name="TWorkflow"/> is abstract.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another workflow is registered under the same name.</exception>
    public VarigBuilder AddWorkflow<TWorkflow>(string name)
        where TWorkflow : Workflow
    {
        _options.AddWorkflow(name, typeof(TWorkflow));
        Services.TryAddTransient<TWorkflow>();
        return this;
    }

    /// <summary>Registers an event type under a name of your choice, for example to keep the name after a class rename.</summary>
    /// <typeparam name="TEvent">The event type. An event type that is not registered uses its class name.</typeparam>
    /// <param name="name">The name the store saves with each event of the type and each wait for it.</param>
    /// <returns>This builder, to chain registrations.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty, or starts with <c>Varig.</c>, which Varig reserves for its own events.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another event type is registered under the same name.</exception>
    public VarigBuilder AddEvent<TEvent>(string name)
        where TEvent : class
    {
        _options.AddEventName(typeof(TEvent), name);
        return this;
    }

    /// <summary>
    /// Registers how to read the correlation key from an event, so <see cref="IWorkflowClient.ReceiveEventAsync"/> can
    /// wake the runs that wait for it.
    /// </summary>
    /// <typeparam name="TEvent">The event type. It keeps the name it has: its class name, unless another registration gave it one.</typeparam>
    /// <param name="correlationKey">Reads the key from an event, such as <c>confirmed =&gt; confirmed.ServiceId</c>.</param>
    /// <returns>This builder, to chain registrations.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="correlationKey"/> is <see langword="null"/>.</exception>
    public VarigBuilder AddEvent<TEvent>(Func<TEvent, string> correlationKey)
        where TEvent : class
    {
        _options.AddCorrelationKey(correlationKey);
        return this;
    }

    /// <summary>Registers an event type under a name of your choice, with how to read the correlation key from an event.</summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="name">The name the store saves with each event of the type and each wait for it.</param>
    /// <param name="correlationKey">Reads the key from an event, such as <c>confirmed =&gt; confirmed.ServiceId</c>.</param>
    /// <returns>This builder, to chain registrations.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="correlationKey"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty, or starts with <c>Varig.</c>, which Varig reserves for its own events.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another event type is registered under the same name.</exception>
    public VarigBuilder AddEvent<TEvent>(string name, Func<TEvent, string> correlationKey)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(correlationKey);
        _options.AddEventName(typeof(TEvent), name);
        _options.AddCorrelationKey(correlationKey);
        return this;
    }

    /// <summary>
    /// Makes an event start a run of a workflow, when no run has the id yet. The event's correlation key is the run's id
    /// and its input.
    /// </summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <typeparam name="TWorkflow">
    /// The workflow to start. Its input is a <see cref="string"/>. Register it with <see cref="AddWorkflow{TWorkflow}()"/>
    /// too.
    /// </typeparam>
    /// <returns>This builder, to chain registrations.</returns>
    /// <remarks>
    /// <para>
    /// The correlation key is the one that <see cref="AddEvent{TEvent}(Func{TEvent, string})"/> reads, or the one that the
    /// caller gives <see cref="IWorkflowClient.PublishEventAsync"/>. As a run's id, it is not empty and does not contain
    /// <c>':'</c>.
    /// </para>
    /// <para>
    /// Otherwise it works as <see cref="StartOnEvent{TEvent, TWorkflow}(Func{TEvent, string}, Func{TEvent, object})"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The input of <typeparamref name="TWorkflow"/> is not a <see cref="string"/>.
    /// </exception>
    public VarigBuilder StartOnEvent<TEvent, TWorkflow>()
        where TEvent : class
        where TWorkflow : Workflow
    {
        VarigOptions.EnsureTakesString(typeof(TWorkflow));
        _options.AddEventStart<TEvent, TWorkflow>(
            static (_, correlationKey) => correlationKey,
            static (_, correlationKey) => correlationKey);
        return this;
    }

    /// <summary>
    /// Makes an event start a run of a workflow, when no run has the id yet. The event's correlation key is the run's id.
    /// </summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <typeparam name="TWorkflow">The workflow to start. Register it with <see cref="AddWorkflow{TWorkflow}()"/> too.</typeparam>
    /// <param name="input">
    /// Makes the run's input from an event. Only the event that starts the run gives the input, so make it from what
    /// every event that can start the run has.
    /// </param>
    /// <returns>This builder, to chain registrations.</returns>
    /// <remarks>
    /// <para>
    /// The correlation key is the one that <see cref="AddEvent{TEvent}(Func{TEvent, string})"/> reads, or the one that the
    /// caller gives <see cref="IWorkflowClient.PublishEventAsync"/>. As a run's id, it is not empty and does not contain
    /// <c>':'</c>.
    /// </para>
    /// <para>
    /// Otherwise it works as <see cref="StartOnEvent{TEvent, TWorkflow}(Func{TEvent, string}, Func{TEvent, object})"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is <see langword="null"/>.</exception>
    public VarigBuilder StartOnEvent<TEvent, TWorkflow>(Func<TEvent, object> input)
        where TEvent : class
        where TWorkflow : Workflow
    {
        ArgumentNullException.ThrowIfNull(input);
        _options.AddEventStart<TEvent, TWorkflow>(
            static (_, correlationKey) => correlationKey,
            (workflowEvent, _) => input(workflowEvent));
        return this;
    }

    /// <summary>
    /// Makes an event start a run of a workflow, when no run has the id yet. The run finds the event at its first wait
    /// for it, as it finds an event that arrives later.
    /// </summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <typeparam name="TWorkflow">The workflow to start. Register it with <see cref="AddWorkflow{TWorkflow}()"/> too.</typeparam>
    /// <param name="workflowId">
    /// Reads the run's id from an event, such as <c>placed =&gt; placed.OrderId</c>. Events that belong to the same run
    /// give the same id.
    /// </param>
    /// <param name="input">
    /// Makes the run's input from an event. Only the event that starts the run gives the input, so make it from what
    /// every event that can start the run has.
    /// </param>
    /// <returns>This builder, to chain registrations.</returns>
    /// <remarks>
    /// <para>
    /// <see cref="IWorkflowClient.ReceiveEventAsync"/> and <see cref="IWorkflowClient.PublishEventAsync"/> store the run
    /// first, and then the event. Register each event type that can come first, and the events can come in any order.
    /// </para>
    /// <para>
    /// An event for a finished run starts nothing. After the finished run is deleted (<see cref="FinishedRunRetention"/>),
    /// an event with its id starts a new run.
    /// </para>
    /// <para>
    /// An event can start runs of several workflows: call this once for each of them, with ids that differ, such as
    /// <c>order-42</c> and <c>invoice-42</c>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="workflowId"/> or <paramref name="input"/> is <see langword="null"/>.
    /// </exception>
    public VarigBuilder StartOnEvent<TEvent, TWorkflow>(Func<TEvent, string> workflowId, Func<TEvent, object> input)
        where TEvent : class
        where TWorkflow : Workflow
    {
        ArgumentNullException.ThrowIfNull(workflowId);
        ArgumentNullException.ThrowIfNull(input);
        _options.AddEventStart<TEvent, TWorkflow>(
            (workflowEvent, _) => workflowId(workflowEvent),
            (workflowEvent, _) => input(workflowEvent));
        return this;
    }

    /// <summary>Registers a message type that workflows send, under its class name.</summary>
    /// <typeparam name="TMessage">The message type.</typeparam>
    /// <returns>This builder, to chain registrations.</returns>
    /// <exception cref="InvalidOperationException">
    /// Another message type is registered under the same name, or this type under another name.
    /// </exception>
    public VarigBuilder AddMessage<TMessage>()
        where TMessage : class => AddMessage<TMessage>(typeof(TMessage).Name);

    /// <summary>Registers a message type that workflows send, under a name of your choice.</summary>
    /// <typeparam name="TMessage">The message type.</typeparam>
    /// <param name="name">
    /// The name the outbox saves with each message of the type. A relay on any instance finds the type by this name, so
    /// keep it after a class rename.
    /// </param>
    /// <returns>This builder, to chain registrations.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">
    /// Another message type is registered under the same name, or this type under another name.
    /// </exception>
    public VarigBuilder AddMessage<TMessage>(string name)
        where TMessage : class
    {
        _options.AddMessage(name, typeof(TMessage));
        return this;
    }
}
