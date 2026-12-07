using System.Runtime.CompilerServices;
using Varig.EntityFrameworkCore;

namespace Varig.Npgsql;

internal sealed class NpgsqlRunPickupQuery : IRunPickupQuery
{
    public FormattableString CreateQuery(RunTableIdentifiers table, DateTimeOffset now, int maxCount) =>
        FormattableStringFactory.Create(
            $$"""
            SELECT * FROM {{table.Table}}
            WHERE {{table.WakeAt}} <= {0} AND ({{table.LeaseExpiresAt}} IS NULL OR {{table.LeaseExpiresAt}} <= {0})
            ORDER BY {{table.WakeAt}}, {{table.CreatedAt}}
            LIMIT {1}
            FOR UPDATE SKIP LOCKED
            """,
            now,
            maxCount);
}
