using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Varig.Storage;

namespace Varig.EntityFrameworkCore;

/// <summary>Keeps Varig's runs in an application's own database, through EF Core.</summary>
public static class EntityFrameworkCoreVarigBuilderExtensions
{
    /// <summary>
    /// Keeps workflow runs, their journals, and events in the database of <typeparamref name="TDbContext"/>, in the
    /// tables that <see cref="VarigModelBuilderExtensions.ApplyVarig"/> maps.
    /// </summary>
    /// <typeparam name="TDbContext">The application's <see cref="DbContext"/>, registered in the services.</typeparam>
    /// <param name="varig">The Varig builder.</param>
    /// <returns>The same builder, to chain calls.</returns>
    /// <remarks>
    /// <para>
    /// Every store call resolves its own instance of <typeparamref name="TDbContext"/> in a new service scope. Varig's
    /// writes therefore never save changes that the application has pending in its own instance.
    /// </para>
    /// <para>
    /// The one exception is the application's choice: <see cref="IDbContextWorkflowStarter"/>, which this method
    /// registers, adds a new run to an instance that the application passes, and the application's own save stores the
    /// run together with its data. This method also adds a save interceptor to the options of
    /// <typeparamref name="TDbContext"/>, so such a save wakes the workers when a provider package sends notifications.
    /// </para>
    /// <para>
    /// The store works with any relational EF Core provider. A provider package, such as Varig.Npgsql or
    /// Varig.SqlServer, adds row locking so instances that share the database pick up different runs.
    /// </para>
    /// </remarks>
    public static VarigBuilder UseEntityFrameworkCore<TDbContext>(this VarigBuilder varig)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(varig);
        varig.Services.Replace(ServiceDescriptor.Singleton<IWorkflowStore>(provider =>
            new EntityFrameworkWorkflowStore<TDbContext>(
                provider.GetRequiredService<IServiceScopeFactory>(),
                provider.GetService<IRunPickupQuery>(),
                provider.GetService<IDueRunNotification>(),
                provider.GetService<ITransactionRollbackDetector>(),
                provider.GetService<INewestRunNumberQuery>())));
        varig.Services.TryAddSingleton(provider => new DueRunSaveChangesInterceptor(
            provider.GetService<IDueRunNotification>(),
            (provider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance).CreateLogger<DueRunSaveChangesInterceptor>()));
        varig.Services.TryAddSingleton<IDbContextWorkflowStarter>(provider => new DbContextWorkflowStarter(
            provider.GetRequiredService<IWorkflowRunFactory>(),
            provider.GetRequiredService<DueRunSaveChangesInterceptor>()));
        varig.Services.ConfigureDbContext<TDbContext>((provider, options) =>
            options.AddInterceptors(provider.GetRequiredService<DueRunSaveChangesInterceptor>()));
        return varig;
    }
}
