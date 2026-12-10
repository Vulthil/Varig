using Microsoft.EntityFrameworkCore;
using Varig.Npgsql.Tests.Fixtures;
using Varig.Shared;

namespace Varig.Npgsql.Tests;

public sealed class EngineTests(PostgresServer server) : RelationalEngineTests
{
    protected override Task<string> CreateDatabaseAsync() => server.CreateDatabaseAsync();

    protected override void UseDatabase(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString);

    protected override void UseStore<TDbContext>(VarigBuilder varig) => varig.UseNpgsql<TDbContext>();
}
