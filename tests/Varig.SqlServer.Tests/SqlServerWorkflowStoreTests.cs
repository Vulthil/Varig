using Varig.Shared;
using Varig.SqlServer.Tests.Fixtures;

namespace Varig.SqlServer.Tests;

public sealed class SqlServerWorkflowStoreTests(SqlServerContainer server)
    : SqlServerDatabaseStoreTests(server, StorePickup.RowLocking);
