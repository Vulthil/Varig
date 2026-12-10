using Microsoft.Extensions.DependencyInjection;
using Varig.Shared;
using Varig.SqlServer.Tests.Fixtures;
using Varig.Storage;

namespace Varig.SqlServer.Tests;

public abstract class SqlServerDatabaseStoreTests(SqlServerContainer server, StorePickup pickup) : WorkflowStoreContractTests
{
    private ServiceProvider? _services;

    protected override async ValueTask<IWorkflowStore> CreateStoreAsync()
    {
        _services = StoreServices.Create(await server.CreateDatabaseAsync(), pickup);
        return _services.GetRequiredService<IWorkflowStore>();
    }

    protected override ValueTask DisposeStoreAsync() => _services?.DisposeAsync() ?? ValueTask.CompletedTask;
}
