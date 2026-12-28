using Microsoft.EntityFrameworkCore;
using Varig.EntityFrameworkCore.Rows;

namespace Varig.EntityFrameworkCore;

/// <summary>Maps Varig's tables in an application's <see cref="DbContext"/>.</summary>
public static class VarigModelBuilderExtensions
{
    /// <summary>
    /// Maps the tables that keep workflow runs, their journals, their event waits, published events, and the messages
    /// that runs send: <c>varig_workflow_runs</c>, <c>varig_journal_entries</c>, <c>varig_event_waits</c>,
    /// <c>varig_events</c>, and <c>varig_outbox</c>.
    /// </summary>
    /// <param name="modelBuilder">The model builder of the application's <see cref="DbContext"/>.</param>
    /// <returns>The same model builder, to chain calls.</returns>
    /// <remarks>
    /// Call it from <see cref="DbContext.OnModelCreating"/>. The tables are then part of the application's model, so
    /// its migrations create and change them like its own tables.
    /// </remarks>
    public static ModelBuilder ApplyVarig(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        return modelBuilder
            .ApplyConfiguration(new WorkflowRunRowConfiguration())
            .ApplyConfiguration(new JournalEntryRowConfiguration())
            .ApplyConfiguration(new EventWaitRowConfiguration())
            .ApplyConfiguration(new WorkflowEventRowConfiguration())
            .ApplyConfiguration(new OutboxMessageRowConfiguration());
    }
}
