using System.Runtime.CompilerServices;
using Varig.EntityFrameworkCore;

namespace Varig.SqlServer;

internal sealed class SqlServerRunPickupQuery : IRunPickupQuery
{
    // UPDLOCK keeps the selected rows locked until the transaction ends, and it makes the read take locks also when
    // READ_COMMITTED_SNAPSHOT is on. READPAST skips the rows that another transaction locks instead of waiting for them.
    // ROWLOCK makes the query lock rows, not pages: another instance's READPAST skips a locked page with all its rows.
    public FormattableString CreateQuery(RunTableIdentifiers table, DateTimeOffset now, int maxCount) =>
        FormattableStringFactory.Create(
            $$"""
            SELECT TOP ({1}) * FROM {{table.Table}} WITH (UPDLOCK, READPAST, ROWLOCK)
            WHERE {{table.WakeAt}} <= {0} AND ({{table.LeaseExpiresAt}} IS NULL OR {{table.LeaseExpiresAt}} <= {0})
            ORDER BY {{table.WakeAt}}, {{table.CreatedAt}}
            """,
            now,
            maxCount);
}
