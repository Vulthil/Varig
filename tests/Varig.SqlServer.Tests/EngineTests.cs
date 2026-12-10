using Microsoft.EntityFrameworkCore;
using Varig.Shared;
using Varig.SqlServer.Tests.Fixtures;

namespace Varig.SqlServer.Tests;

public sealed class EngineTests(SqlServerContainer server) : RelationalEngineTests
{
    protected override Task<string> CreateDatabaseAsync() => server.CreateDatabaseAsync();

    protected override void UseDatabase(DbContextOptionsBuilder options, string connectionString) =>
        options.UseSqlServer(connectionString);

    protected override void UseStore<TDbContext>(VarigBuilder varig) => varig.UseSqlServer<TDbContext>();
}
