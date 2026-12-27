using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Varig.EntityFrameworkCore.Rows;

internal sealed class WorkflowRunRowConfiguration : IEntityTypeConfiguration<WorkflowRunRow>
{
    public void Configure(EntityTypeBuilder<WorkflowRunRow> builder)
    {
        builder.ToTable("varig_workflow_runs");
        builder.HasKey(run => run.Id);
        builder.Property(run => run.Status).HasConversion<string>().HasMaxLength(16);

        // A row that a Varig without versions stored, or inserts during a rolling deploy, holds a run of version 1.
        builder.Property(run => run.WorkflowVersion).HasDefaultValue(1);
        builder.Property(run => run.LeaseOwner).HasMaxLength(256);
        builder.Property(run => run.TraceParent).HasMaxLength(128);
        builder.Property(run => run.TraceState).HasMaxLength(512);
        builder.HasIndex(run => run.WakeAt);

        // The database counts the runs, so an event can tell which runs existed when it was published.
        builder.Property(run => run.Number).ValueGeneratedOnAdd();
        builder.HasIndex(run => run.Number).IsUnique();

        // A cancel request reaches a run's children, which the store finds by their parent.
        builder.HasIndex(run => run.ParentWorkflowId);

        // The retention finds the runs that finished first, and the oldest unfinished run.
        builder.HasIndex(run => run.FinishedAt);
    }
}
