using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Varig.EntityFrameworkCore;
using Varig.Storage;

namespace Varig.Npgsql;

/// <summary>Keeps Varig's runs in an application's PostgreSQL database.</summary>
public static class NpgsqlVarigBuilderExtensions
{
    /// <summary>
    /// Keeps workflow runs, their journals, and events in the PostgreSQL database of <typeparamref name="TDbContext"/>,
    /// as <see cref="EntityFrameworkCoreVarigBuilderExtensions.UseEntityFrameworkCore"/> does, picks up due runs with
    /// <c>SELECT ... FOR UPDATE SKIP LOCKED</c>, and wakes the worker with <c>LISTEN</c> and <c>NOTIFY</c>.
    /// </summary>
    /// <typeparam name="TDbContext">
    /// The application's <see cref="DbContext"/>, registered in the services with the Npgsql provider. Its
    /// <see cref="DbContext.OnModelCreating"/> calls <see cref="VarigModelBuilderExtensions.ApplyVarig"/>.
    /// </typeparam>
    /// <param name="varig">The Varig builder.</param>
    /// <returns>The same builder, to chain calls.</returns>
    /// <remarks>
    /// <para>
    /// Instances that share the database look for due runs at the same time without waiting for each other: each one
    /// skips the runs that another one is leasing, and leases the next ones.
    /// </para>
    /// <para>
    /// A write that makes a run due at once sends a <c>NOTIFY</c> when its transaction commits: a new run, an event that
    /// wakes parked runs, a park that finds a stored event, and a released lease. The worker of every instance listens
    /// on a connection of its own, and looks for due runs as soon as a notification arrives. It still looks every
    /// <see cref="VarigBuilder.PollingInterval"/>, which finds the runs whose timers came due, and the runs whose
    /// notification was lost while the listener was not connected.
    /// </para>
    /// </remarks>
    public static VarigBuilder UseNpgsql<TDbContext>(this VarigBuilder varig)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(varig);
        varig.UseEntityFrameworkCore<TDbContext>();
        varig.Services.Replace(ServiceDescriptor.Singleton<IRunPickupQuery, NpgsqlRunPickupQuery>());
        varig.Services.Replace(ServiceDescriptor.Singleton<IDueRunNotification, NpgsqlDueRunNotification>());
        varig.Services.Replace(ServiceDescriptor.Singleton<IDueRunSignal>(provider =>
            new NpgsqlDueRunListener(
                () => CreateListenerConnection<TDbContext>(provider),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance)));
        return varig;
    }

    private static NpgsqlConnection CreateListenerConnection<TDbContext>(IServiceProvider services)
        where TDbContext : DbContext
    {
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TDbContext>();

        // The scope disposes the context's connection, but the listener keeps its connection open for as long as it
        // runs. A clone has the same settings and credentials, and the listener owns it.
        return context.Database.GetDbConnection() is ICloneable connection and NpgsqlConnection
            ? (NpgsqlConnection)connection.Clone()
            : throw new InvalidOperationException(
                $"'{typeof(TDbContext).Name}' does not use the Npgsql provider. Register it with options.UseNpgsql(...).");
    }
}
