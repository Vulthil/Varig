using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using Varig.Shared;

namespace Varig.SqlServer.Tests.Fixtures;

public sealed class SqlServerContainer : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04").Build();

    private int _databaseCount;

    public ValueTask InitializeAsync() => new(_container.StartAsync());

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

        var connectionString = new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = name }
            .ConnectionString;
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlServer(connectionString).Options;
        await using var context = new TestDbContext(options);
        await context.Database.EnsureCreatedAsync();
        return connectionString;
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
#pragma warning disable CA2100 // The statements create databases whose names the fixture makes; no input reaches them.
        await using var command = new SqlCommand(sql, connection);
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync();
    }
}
