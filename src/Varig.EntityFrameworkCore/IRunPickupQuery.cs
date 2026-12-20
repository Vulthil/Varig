using System.Diagnostics.CodeAnalysis;

namespace Varig.EntityFrameworkCore;

/// <summary>
/// Writes the SQL that picks up due runs with row locks in one database's dialect, so instances that share the database
/// lease different runs at the same time instead of trying the same ones. A provider package, such as Varig.Npgsql,
/// registers it.
/// </summary>
/// <remarks>
/// The store runs the query in a transaction and leases the runs it returns before the transaction ends. Without a
/// pickup query the store still leases a run to one instance at a time, but instances that look for due runs at the
/// same time try the same runs, and all but one of them find nothing.
/// </remarks>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public interface IRunPickupQuery
{
    /// <summary>Creates the query that selects and locks up to <paramref name="maxCount"/> due runs.</summary>
    /// <param name="table">The runs table and its columns, as the application's <c>DbContext</c> maps them.</param>
    /// <param name="now">
    /// The current time. A run is due when its wake time is at or before <paramref name="now"/> and it has no lease or
    /// its lease ended at or before <paramref name="now"/>.
    /// </param>
    /// <param name="maxCount">The most runs to select.</param>
    /// <returns>
    /// A query that returns every column of the selected rows, earliest wake time first, then earliest creation time. It
    /// locks the rows until the transaction ends, and it skips rows that another transaction has locked instead of
    /// waiting for them.
    /// </returns>
    FormattableString CreateQuery(RunTableIdentifiers table, DateTimeOffset now, int maxCount);
}
