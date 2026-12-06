using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Varig.Runtime;
using Varig.Storage;

namespace Varig;

/// <summary>Adds Varig to a service collection.</summary>
public static class VarigServiceCollectionExtensions
{
    /// <summary>
    /// Adds the <see cref="IWorkflowClient"/> and the <see cref="WorkflowEngine"/>, and registers workflows and events.
    /// </summary>
    /// <param name="services">The services to add Varig to.</param>
    /// <param name="configure">
    /// Registers workflows and configures the engine. A storage provider adds its <see cref="IWorkflowStore"/> here too.
    /// </param>
    /// <returns>The same services, to chain calls.</returns>
    /// <remarks>Calling it again adds to the earlier registrations.</remarks>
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
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IWorkflowClient>(provider => new WorkflowClient(
            provider.GetRequiredService<IWorkflowStore>(),
            provider.GetRequiredService<TimeProvider>(),
            options));
        services.TryAddSingleton(provider => new WorkflowEngine(
            provider.GetRequiredService<IWorkflowStore>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<TimeProvider>(),
            options,
            provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance));
        return options;
    }
}
