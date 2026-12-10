using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Varig.EntityFrameworkCore;
using Varig.Shared;

namespace Varig.SqlServer.Tests.Fixtures;

internal static class StoreServices
{
    public static IServiceCollection AddSqlServerStore(
        this IServiceCollection services,
        string connectionString,
        StorePickup pickup,
        Action<VarigBuilder>? configureVarig = null)
    {
        services.AddDbContext<TestDbContext>(options => options.UseSqlServer(connectionString));
        services.AddVarig(varig =>
        {
            UseStore<TestDbContext>(varig, pickup);
            configureVarig?.Invoke(varig);
        });
        return services;
    }

    public static void UseStore<TDbContext>(VarigBuilder varig, StorePickup pickup)
        where TDbContext : DbContext
    {
        if (pickup == StorePickup.RowLocking)
        {
            varig.UseSqlServer<TDbContext>();
        }
        else
        {
            varig.UseEntityFrameworkCore<TDbContext>();
        }
    }

    public static ServiceProvider Create(string connectionString, StorePickup pickup) =>
        new ServiceCollection().AddSqlServerStore(connectionString, pickup).BuildServiceProvider();
}
