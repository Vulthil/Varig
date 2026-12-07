using Microsoft.Extensions.DependencyInjection;
using Varig.Npgsql.Tests.Fixtures;
using Varig.Shared;
using Varig.Storage;

namespace Varig.Npgsql.Tests;

public abstract class PostgresWorkflowStoreTests(PostgresServer server, StorePickup pickup) : WorkflowStoreContractTests
{
    private ServiceProvider? _services;

    protected override async ValueTask<IWorkflowStore> CreateStoreAsync()
    {
        _services = StoreServices.Create(await server.CreateDatabaseAsync(), pickup);
        return _services.GetRequiredService<IWorkflowStore>();
    }

    protected override ValueTask DisposeStoreAsync() => _services?.DisposeAsync() ?? ValueTask.CompletedTask;
}
