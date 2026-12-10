using Varig.Shared;
using Varig.SqlServer.Tests.Fixtures;

namespace Varig.SqlServer.Tests;

public sealed class EntityFrameworkCoreWorkflowStoreTests(SqlServerContainer server)
    : SqlServerDatabaseStoreTests(server, StorePickup.EntityFrameworkCore);
