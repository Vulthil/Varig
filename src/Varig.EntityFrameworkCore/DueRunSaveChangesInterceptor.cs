using System.Runtime.CompilerServices;
using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Varig.EntityFrameworkCore;

internal sealed class DueRunSaveChangesInterceptor(IDueRunNotification? dueRunNotification, ILogger logger)
    : SaveChangesInterceptor
{
    private static readonly object NewRun = new();

    // The keys are weak, so a context that is disposed before it saves its new run does not stay in memory.
    private readonly ConditionalWeakTable<DbContext, object> _contextsWithNewRuns = new();

    public void RecordNewRun(DbContext context)
    {
        if (dueRunNotification is not null)
        {
            _contextsWithNewRuns.AddOrUpdate(context, NewRun);
        }
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (dueRunNotification is not null && TakeNewRun(eventData.Context) is { } context)
        {
            Notify(context, dueRunNotification);
        }

        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        if (dueRunNotification is not null && TakeNewRun(eventData.Context) is { } context)
        {
            await NotifyAsync(context, dueRunNotification, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private static bool InTransaction(DbContext context) =>
        context.Database.CurrentTransaction is not null || Transaction.Current is not null;

    private DbContext? TakeNewRun(DbContext? context) =>
        context is not null && _contextsWithNewRuns.Remove(context) ? context : null;

    private void Notify(DbContext context, IDueRunNotification notification)
    {
        if (InTransaction(context))
        {
            context.Database.ExecuteSql(notification.CreateCommand());
            return;
        }

        try
        {
            context.Database.ExecuteSql(notification.CreateCommand());
        }
        catch (Exception exception)
        {
            Log.NewRunNotificationFailed(logger, exception);
        }
    }

    private async Task NotifyAsync(DbContext context, IDueRunNotification notification, CancellationToken cancellationToken)
    {
        if (InTransaction(context))
        {
            // In the application's transaction, the notification goes out when the transaction commits, and never for
            // one that rolls back. A failure aborts the transaction, so the application must see it before it commits.
            await context.Database.ExecuteSqlAsync(notification.CreateCommand(), cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            // The save has committed. The notification no longer depends on the caller's token, and an exception would
            // tell the application that its save failed. Polling finds the run if the notification is lost.
            await context.Database.ExecuteSqlAsync(notification.CreateCommand(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Log.NewRunNotificationFailed(logger, exception);
        }
    }
}
