using Varig.Npgsql.Tests.Fixtures;

namespace Varig.Npgsql.Tests;

public sealed class NpgsqlWorkflowStoreTests(PostgresServer server)
    : PostgresWorkflowStoreTests(server, StorePickup.SkipLocked);
