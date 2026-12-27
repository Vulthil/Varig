using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Testcontainers.Xunit;
using Varig.Shared;
using Xunit.Sdk;

namespace Varig.Npgsql.Tests.Fixtures;

public sealed class PostgresServer(IMessageSink messageSink)
    : DbContainerFixture<PostgreSqlBuilder, PostgreSqlContainer>(messageSink)
{
    private const string TemplateDatabase = "varig_template";

    // Two copies of one template made at the same time can fail with "source database is being accessed by other
    // users", so the copies are made one at a time.
    private readonly SemaphoreSlim _creationGate = new(1, 1);
    private int _databaseCount;

    public override DbProviderFactory DbProviderFactory => NpgsqlFactory.Instance;

    public async Task<string> CreateDatabaseAsync()
    {
        var name = $"test_{Interlocked.Increment(ref _databaseCount)}";
        await _creationGate.WaitAsync();
        try
        {
            await ExecuteAsync($"CREATE DATABASE {name} TEMPLATE {TemplateDatabase}");
        }
        finally
        {
            _creationGate.Release();
        }

        return ConnectionStringFor(name);
    }

    // Every test database keeps its own pool of idle connections for the rest of the run, so the tests together hold
    // more than PostgreSQL's default of 100 connections.
    protected override PostgreSqlBuilder Configure() =>
        new PostgreSqlBuilder("postgres:18.1").WithCommand("-c", "max_connections=1000");

    protected override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        await ExecuteAsync($"CREATE DATABASE {TemplateDatabase}");

        // A pooled connection would stay open on the template, and PostgreSQL copies only a template nobody uses.
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseNpgsql(ConnectionStringFor(TemplateDatabase) + ";Pooling=false")
            .Options;
        await using var context = new TestDbContext(options);
        await context.Database.EnsureCreatedAsync();
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        _creationGate.Dispose();
        await base.DisposeAsyncCore();
    }

    private string ConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(ConnectionString) { Database = database }.ConnectionString;

    private async Task ExecuteAsync(string sql)
    {
        await using var command = CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
