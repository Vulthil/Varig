using System.Diagnostics.CodeAnalysis;

namespace Varig.EntityFrameworkCore;

/// <summary>
/// Writes the SQL that tells every instance that runs became due, in one database's dialect, so their workers look for
/// the runs at once instead of at the end of the polling interval. A provider package, such as Varig.Npgsql, registers
/// it together with the <see cref="Varig.Storage.IDueRunSignal"/> that receives the notification.
/// </summary>
/// <remarks>
/// The store runs the command in the transaction of each write that makes a run due at once: a new run, an event that
/// wakes parked runs, a park that finds a stored event, and a released lease. A database that sends the notification
/// when the transaction commits, as PostgreSQL does, never announces a write that it rolled back.
/// </remarks>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public interface IDueRunNotification
{
    /// <summary>Creates the command that tells every instance that runs became due.</summary>
    /// <returns>A command that the store runs as it is. The store ignores what it returns.</returns>
    FormattableString CreateCommand();
}
