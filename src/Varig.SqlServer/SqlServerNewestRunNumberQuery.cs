using System.Runtime.CompilerServices;
using Varig.EntityFrameworkCore;

namespace Varig.SqlServer;

internal sealed class SqlServerNewestRunNumberQuery : INewestRunNumberQuery
{
    // An open transaction that added a run locks the row with the highest number. Without NOLOCK, every publish waits
    // until the application ends that transaction. A hint is used instead of a READ UNCOMMITTED transaction, because the
    // isolation level can stay on the pooled connection, and the application's next query would read uncommitted data.
    public FormattableString CreateQuery(RunTableIdentifiers table) =>
        FormattableStringFactory.Create($"SELECT MAX({table.Number}) AS [Value] FROM {table.Table} WITH (NOLOCK)");
}
