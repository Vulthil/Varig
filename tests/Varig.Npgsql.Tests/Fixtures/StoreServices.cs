using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Varig.EntityFrameworkCore;
using Varig.Shared;

namespace Varig.Npgsql.Tests.Fixtures;

internal static class StoreServices
{
    public static IServiceCollection AddPostgresStore(
        this IServiceCollection services,
        string connectionString,
        StorePickup pickup,
        Action<VarigBuilder>? configureVarig = null)
    {
        services.AddDbContext<TestDbContext>(options => options.UseNpgsql(connectionString));
        services.AddVarig(varig =>
        {
            UseStore(varig, pickup);
            configureVarig?.Invoke(varig);
        });
        return services;
    }

    public static void UseStore(VarigBuilder varig, StorePickup pickup)
    {
        if (pickup == StorePickup.RowLocking)
        {
            varig.UseNpgsql<TestDbContext>();
        }
        else
        {
            varig.UseEntityFrameworkCore<TestDbContext>();
        }
    }

    public static ServiceProvider Create(string connectionString, StorePickup pickup) =>
        new ServiceCollection().AddPostgresStore(connectionString, pickup).BuildServiceProvider();
}
