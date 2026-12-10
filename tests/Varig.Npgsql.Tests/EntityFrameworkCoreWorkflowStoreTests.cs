using Varig.Npgsql.Tests.Fixtures;
using Varig.Shared;

namespace Varig.Npgsql.Tests;

public sealed class EntityFrameworkCoreWorkflowStoreTests(PostgresServer server)
    : PostgresWorkflowStoreTests(server, StorePickup.EntityFrameworkCore);
