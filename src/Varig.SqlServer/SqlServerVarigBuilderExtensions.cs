using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Varig.EntityFrameworkCore;

namespace Varig.SqlServer;

/// <summary>Keeps Varig's runs in an application's SQL Server or Azure SQL database.</summary>
public static class SqlServerVarigBuilderExtensions
{
    /// <summary>
    /// Keeps workflow runs, their journals, and events in the SQL Server database of <typeparamref name="TDbContext"/>,
    /// as <see cref="EntityFrameworkCoreVarigBuilderExtensions.UseEntityFrameworkCore"/> does, picks up due runs with
    /// <c>UPDLOCK</c> and <c>READPAST</c>, and runs again a transaction that SQL Server ends as a deadlock victim.
    /// </summary>
    /// <typeparam name="TDbContext">
    /// The application's <see cref="DbContext"/>, registered in the services with the SQL Server provider. Its
    /// <see cref="DbContext.OnModelCreating"/> calls <see cref="VarigModelBuilderExtensions.ApplyVarig"/>.
    /// </typeparam>
    /// <param name="varig">The Varig builder.</param>
    /// <returns>The same builder, to chain calls.</returns>
    /// <remarks>
    /// <para>
    /// Instances that share the database look for due runs at the same time without waiting for each other: each one
    /// skips the runs that another one is leasing, and leases the next ones. The pickup also works when the database has
    /// <c>READ_COMMITTED_SNAPSHOT</c> on, as Azure SQL Database has.
    /// </para>
    /// <para>
    /// SQL Server has no notifications that a worker can listen for, so the worker finds due runs by polling, every
    /// <see cref="VarigBuilder.PollingInterval"/>. A shorter interval starts new runs sooner, at the cost of more queries.
    /// </para>
    /// </remarks>
    public static VarigBuilder UseSqlServer<TDbContext>(this VarigBuilder varig)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(varig);
        varig.UseEntityFrameworkCore<TDbContext>();
        varig.Services.Replace(ServiceDescriptor.Singleton<IRunPickupQuery, SqlServerRunPickupQuery>());
        varig.Services.Replace(ServiceDescriptor.Singleton<ITransactionRollbackDetector, SqlServerDeadlockDetector>());
        varig.Services.Replace(ServiceDescriptor.Singleton<INewestRunNumberQuery, SqlServerNewestRunNumberQuery>());
        return varig;
    }
}
