using System.Data.Common;
using Microsoft.Data.SqlClient;
using Varig.EntityFrameworkCore;

namespace Varig.SqlServer;

internal sealed class SqlServerDeadlockDetector : ITransactionRollbackDetector
{
    // SQL Server ends one transaction of a deadlock with error 1205 and rolls it back. SqlClient reports no SQLSTATE, so
    // the store cannot recognize the error by its SQLSTATE class.
    private const int DeadlockVictim = 1205;

    public bool IsRolledBack(DbException exception) => exception is SqlException { Number: DeadlockVictim };
}
