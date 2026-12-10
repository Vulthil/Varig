using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Varig.Shared;

namespace Varig.Npgsql.Tests.Fixtures;

public sealed class PostgresServer : IAsyncLifetime
{
    private const string TemplateDatabase = "varig_template";

    // Every test database keeps its own pool of idle connections for the rest of the run, so the tests together hold
    // more than PostgreSQL's default of 100 connections.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.1")
        .WithCommand("-c", "max_connections=500")
        .Build();

    // Two copies of one template made at the same time can fail with "source database is being accessed by other
    // users", so the copies are made one at a time.
    private readonly SemaphoreSlim _creationGate = new(1, 1);
    private int _databaseCount;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await ExecuteAsync($"CREATE DATABASE {TemplateDatabase}");

        // A pooled connection would stay open on the template, and PostgreSQL copies only a template nobody uses.
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseNpgsql(ConnectionStringFor(TemplateDatabase) + ";Pooling=false")
            .Options;
        await using var context = new TestDbContext(options);
        await context.Database.EnsureCreatedAsync();
    }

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

    public async ValueTask DisposeAsync()
    {
        _creationGate.Dispose();
        await _container.DisposeAsync();
    }

    private string ConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database }.ConnectionString;

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
#pragma warning disable CA2100 // The statements create databases whose names the fixture makes; no input reaches them.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync();
    }
}
