using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Varig.Messaging;

namespace Varig.RabbitMq;

/// <summary>Registers RabbitMQ as Varig's message transport.</summary>
public static class RabbitMqVarigBuilderExtensions
{
    /// <summary>
    /// Sends the messages of the outbox to RabbitMQ, and receives the events that <see cref="RabbitMqBuilder.Receive{TEvent}"/>
    /// registers from it.
    /// </summary>
    /// <param name="varig">The Varig builder.</param>
    /// <param name="configure">Sets the connection and the queue, and registers the events to receive.</param>
    /// <returns>The Varig builder, to chain registrations.</returns>
    /// <remarks>
    /// The background worker of <see cref="VarigServiceCollectionExtensions.AddVarig"/> also consumes the queue, so
    /// <see cref="VarigBuilder.WorkerEnabled"/> set to <see langword="false"/> receives no events. A second call configures
    /// the same transport.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="varig"/> or <paramref name="configure"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">An event is registered to receive, but no queue name is set.</exception>
    public static VarigBuilder UseRabbitMq(this VarigBuilder varig, Action<RabbitMqBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(varig);
        ArgumentNullException.ThrowIfNull(configure);
        var options = FindOptions(varig.Services) ?? AddServices(varig);
        configure(new RabbitMqBuilder(options));
        options.Validate();
        return varig;
    }

    private static RabbitMqOptions? FindOptions(IServiceCollection services) =>
        services
            .Where(descriptor => descriptor.ServiceType == typeof(RabbitMqOptions))
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<RabbitMqOptions>()
            .FirstOrDefault();

    private static RabbitMqOptions AddServices(VarigBuilder varig)
    {
        var options = new RabbitMqOptions();
        var services = varig.Services;
        services.AddSingleton(options);
        services.TryAddSingleton(provider => new RabbitMqConnection(options, provider));
        services.Replace(ServiceDescriptor.Singleton<IMessageTransport>(provider =>
            new RabbitMqTransport(provider.GetRequiredService<RabbitMqConnection>())));
        services.AddHostedService(provider => new RabbitMqConsumer(
            provider.GetRequiredService<RabbitMqConnection>(),
            options,
            provider.GetRequiredService<IWorkflowClient>(),
            provider.GetRequiredService<IEventRegistry>(),
            varig.JsonSerializerOptions,
            varig.WorkerEnabled,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance));
        return options;
    }
}
