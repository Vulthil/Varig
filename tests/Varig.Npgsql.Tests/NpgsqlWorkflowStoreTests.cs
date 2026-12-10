using Varig.Npgsql.Tests.Fixtures;
using Varig.Shared;

namespace Varig.Npgsql.Tests;

public sealed class NpgsqlWorkflowStoreTests(PostgresServer server)
    : PostgresWorkflowStoreTests(server, StorePickup.RowLocking);
