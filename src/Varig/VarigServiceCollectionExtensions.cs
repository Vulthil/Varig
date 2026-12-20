using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Varig.Messaging;
using Varig.Runtime;
using Varig.Storage;

namespace Varig;

/// <summary>Adds Varig to a service collection.</summary>
public static class VarigServiceCollectionExtensions
{
    /// <summary>
    /// Adds the <see cref="IWorkflowClient"/>, the <see cref="WorkflowEngine"/>, and a background worker that executes
    /// due runs, and registers workflows and events.
    /// </summary>
    /// <param name="services">The services to add Varig to.</param>
    /// <param name="configure">
    /// Registers workflows and configures the engine. A storage provider adds its <see cref="IWorkflowStore"/> here too.
    /// </param>
    /// <returns>The same services, to chain calls.</returns>
    /// <remarks>
    /// <para>Calling it again adds to the earlier registrations.</para>
    /// <para>
    /// The worker is an <see cref="Microsoft.Extensions.Hosting.IHostedService"/>, so it runs when the application runs
    /// as a .NET host. Turn it off with <see cref="VarigBuilder.WorkerEnabled"/>.
    /// </para>
    /// </remarks>
    public static IServiceCollection AddVarig(this IServiceCollection services, Action<VarigBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        var options = FindOptions(services) ?? AddCoreServices(services);
        configure(new VarigBuilder(services, options));
        return services;
    }

    private static VarigOptions? FindOptions(IServiceCollection services) =>
        services
            .Where(descriptor => descriptor.ServiceType == typeof(VarigOptions))
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<VarigOptions>()
            .FirstOrDefault();

    private static VarigOptions AddCoreServices(IServiceCollection services)
    {
        var options = new VarigOptions();
        services.AddSingleton(options);
        services.AddSingleton<IEventRegistry>(options);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(provider => new WorkflowRunFactory(provider.GetRequiredService<TimeProvider>(), options));
        services.TryAddSingleton<IWorkflowRunFactory>(provider => provider.GetRequiredService<WorkflowRunFactory>());
        services.TryAddSingleton<IWorkflowClient>(provider => new WorkflowClient(
            provider.GetRequiredService<IWorkflowStore>(),
            provider.GetRequiredService<IWorkflowRunFactory>(),
            provider.GetRequiredService<TimeProvider>(),
            options));
        services.TryAddSingleton<MessageSignal>();
        services.TryAddSingleton(provider => new VarigMetrics(provider.GetService<IMeterFactory>()));
        services.TryAddSingleton(provider => new WorkflowEngine(
            provider.GetRequiredService<IWorkflowStore>(),
            provider.GetRequiredService<WorkflowRunFactory>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetService<IMessageTransport>(),
            provider.GetRequiredService<MessageSignal>(),
            provider.GetRequiredService<TimeProvider>(),
            options,
            provider.GetRequiredService<VarigMetrics>(),
            provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance));
        services.AddHostedService(provider => new WorkflowWorker(
            provider.GetRequiredService<WorkflowEngine>(),
            options,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IDueRunSignal>(),
            provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance));
        services.AddHostedService(provider => new MessageRelay(
            provider.GetRequiredService<WorkflowEngine>(),
            options,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IMessageTransport>(),
            provider.GetRequiredService<MessageSignal>(),
            provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance));
        services.AddHostedService(provider => new RunRetention(
            provider.GetRequiredService<IWorkflowStore>(),
            options,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance));
        return options;
    }
}
