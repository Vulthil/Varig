using System.Diagnostics.CodeAnalysis;
using System.Data.Common;

namespace Varig.EntityFrameworkCore;

/// <summary>
/// Recognizes the errors with which one database reports that it rolled a transaction back because the transaction
/// conflicted with another one, such as a deadlock, so the store runs the transaction again. A provider package, such as
/// Varig.SqlServer, registers it.
/// </summary>
/// <remarks>
/// The store always runs again a transaction that failed with SQLSTATE class 40 ("transaction rollback"), which databases
/// such as PostgreSQL report. A database whose client library reports no SQLSTATE needs a detector. Without one, a
/// conflict fails the store call: a run that was executing replays later, and a publish throws to its caller.
/// </remarks>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public interface ITransactionRollbackDetector
{
    /// <summary>Tells whether the database rolled the transaction back when it raised <paramref name="exception"/>.</summary>
    /// <param name="exception">An error that the database raised in a transaction of the store.</param>
    /// <returns>
    /// <see langword="true"/> when the database rolled the whole transaction back and running it again is safe;
    /// otherwise <see langword="false"/>.
    /// </returns>
    bool IsRolledBack(DbException exception);
}
