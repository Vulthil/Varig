using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Varig.EntityFrameworkCore;

namespace Varig.Npgsql;

/// <summary>Keeps Varig's runs in an application's PostgreSQL database.</summary>
public static class NpgsqlVarigBuilderExtensions
{
    /// <summary>
    /// Keeps workflow runs, their journals, and events in the PostgreSQL database of <typeparamref name="TDbContext"/>,
    /// as <see cref="EntityFrameworkCoreVarigBuilderExtensions.UseEntityFrameworkCore"/> does, and picks up due runs
    /// with <c>SELECT ... FOR UPDATE SKIP LOCKED</c>.
    /// </summary>
    /// <typeparam name="TDbContext">
    /// The application's <see cref="DbContext"/>, registered in the services with the Npgsql provider. Its
    /// <see cref="DbContext.OnModelCreating"/> calls <see cref="VarigModelBuilderExtensions.ApplyVarig"/>.
    /// </typeparam>
    /// <param name="varig">The Varig builder.</param>
    /// <returns>The same builder, to chain calls.</returns>
    /// <remarks>
    /// Instances that share the database look for due runs at the same time without waiting for each other: each one
    /// skips the runs that another one is leasing, and leases the next ones.
    /// </remarks>
    public static VarigBuilder UseNpgsql<TDbContext>(this VarigBuilder varig)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(varig);
        varig.UseEntityFrameworkCore<TDbContext>();
        varig.Services.Replace(ServiceDescriptor.Singleton<IRunPickupQuery, NpgsqlRunPickupQuery>());
        return varig;
    }
}
