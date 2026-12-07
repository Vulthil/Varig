using Varig.Npgsql.Tests.Fixtures;

namespace Varig.Npgsql.Tests;

public sealed class EntityFrameworkCoreWorkflowStoreTests(PostgresServer server)
    : PostgresWorkflowStoreTests(server, StorePickup.EntityFrameworkCore);
