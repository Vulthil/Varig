using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using Testcontainers.Xunit;
using Varig.Shared;
using Xunit.Sdk;

namespace Varig.SqlServer.Tests.Fixtures;

public sealed class SqlServerContainer(IMessageSink messageSink)
    : DbContainerFixture<MsSqlBuilder, MsSqlContainer>(messageSink)
{
    private int _databaseCount;

    public override DbProviderFactory DbProviderFactory => SqlClientFactory.Instance;

    public async Task<string> CreateDatabaseAsync(bool readCommittedSnapshot = false)
    {
        var name = $"test_{Interlocked.Increment(ref _databaseCount)}";
        await ExecuteAsync($"CREATE DATABASE [{name}]");

        // Azure SQL Database turns READ_COMMITTED_SNAPSHOT on, so a read at READ COMMITTED reads the last committed
        // version of a row instead of waiting for its lock. The option needs a database that no connection uses yet.
        if (readCommittedSnapshot)
        {
            await ExecuteAsync($"ALTER DATABASE [{name}] SET READ_COMMITTED_SNAPSHOT ON");
        }

        var connectionString = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = name }.ConnectionString;
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlServer(connectionString).Options;
        await using var context = new TestDbContext(options);
        await context.Database.EnsureCreatedAsync();
        return connectionString;
    }

    protected override MsSqlBuilder Configure() => new("mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04");

    private async Task ExecuteAsync(string sql)
    {
        await using var command = CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
