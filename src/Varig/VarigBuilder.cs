using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Varig.Runtime;

namespace Varig;

/// <summary>Registers workflows and events, and configures the engine, inside <see cref="VarigServiceCollectionExtensions.AddVarig"/>.</summary>
/// <remarks>
/// The store saves the name of each run's workflow and of each event type, and a parked run finds both by that name.
/// The name is the class name by default. Renaming a class while runs are parked breaks those runs, so keep the old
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
    /// Five minutes by default. A step that runs longer than the lease can run on two instances at once, so set it
    /// above the longest step.
    /// </value>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public TimeSpan LeaseDuration
    {
        get => _options.LeaseDuration;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _options.LeaseDuration = value;
        }
    }

    /// <summary>Registers a workflow under its class name.</summary>
    /// <typeparam name="TWorkflow">The workflow, a class that derives from <see cref="Workflow{TInput, TResult}"/>.</typeparam>
    /// <returns>This builder, to chain registrations.</returns>
    /// <exception cref="ArgumentException"><typeparamref name="TWorkflow"/> does not derive from <see cref="Workflow{TInput, TResult}"/>.</exception>
    /// <exception cref="InvalidOperationException">Another workflow is registered under the same name.</exception>
    public VarigBuilder AddWorkflow<TWorkflow>()
        where TWorkflow : class => AddWorkflow<TWorkflow>(typeof(TWorkflow).Name);

    /// <summary>Registers a workflow under a name of your choice, for example to keep the name after a class rename.</summary>
    /// <typeparam name="TWorkflow">The workflow, a class that derives from <see cref="Workflow{TInput, TResult}"/>.</typeparam>
    /// <param name="name">The name the store saves with each run of the workflow.</param>
    /// <returns>This builder, to chain registrations.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty, or <typeparamref name="TWorkflow"/> does not derive from
    /// <see cref="Workflow{TInput, TResult}"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">Another workflow is registered under the same name.</exception>
    public VarigBuilder AddWorkflow<TWorkflow>(string name)
        where TWorkflow : class
    {
        _options.AddWorkflow(name, typeof(TWorkflow));
        Services.TryAddTransient<TWorkflow>();
        return this;
    }

    /// <summary>Registers an event type under a name of your choice, for example to keep the name after a class rename.</summary>
    /// <typeparam name="TEvent">The event type. An event type that is not registered uses its class name.</typeparam>
    /// <param name="name">The name the store saves with each event of the type and each wait for it.</param>
    /// <returns>This builder, to chain registrations.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">Another event type is registered under the same name.</exception>
    public VarigBuilder AddEvent<TEvent>(string name)
        where TEvent : class
    {
        _options.AddEventName(typeof(TEvent), name);
        return this;
    }
}
