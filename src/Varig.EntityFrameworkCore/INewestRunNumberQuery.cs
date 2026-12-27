using System.Diagnostics.CodeAnalysis;

namespace Varig.EntityFrameworkCore;

/// <summary>
/// Writes the SQL that reads the highest number of a stored run in one database's dialect, without waiting for a
/// transaction that stores a run. A provider package, such as Varig.SqlServer, registers it for a database whose reads
/// wait for the locks of open transactions.
/// </summary>
/// <remarks>
/// The database numbers the runs in the order it stores them, and the store reads the highest number before it saves an
/// event. The event then matches every run up to that number, whatever the clocks of the instances say. Without this
/// query the store reads the number with a plain <c>MAX</c>.
/// </remarks>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public interface INewestRunNumberQuery
{
    /// <summary>Creates the query that reads the highest number of a stored run.</summary>
    /// <param name="table">The runs table and its columns, as the application's <c>DbContext</c> maps them.</param>
    /// <returns>
    /// A query that returns one row with one column named <c>Value</c>: the highest number, or <c>NULL</c> when the
    /// table is empty. The number may belong to a run whose transaction has not committed yet.
    /// </returns>
    FormattableString CreateQuery(RunTableIdentifiers table);
}
