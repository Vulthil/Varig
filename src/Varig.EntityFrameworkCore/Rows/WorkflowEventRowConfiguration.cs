using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Varig.EntityFrameworkCore.Rows;

internal sealed class WorkflowEventRowConfiguration : IEntityTypeConfiguration<WorkflowEventRow>
{
    public void Configure(EntityTypeBuilder<WorkflowEventRow> builder)
    {
        builder.ToTable("varig_events");
        builder.HasKey(workflowEvent => workflowEvent.Id);
        builder.Property(workflowEvent => workflowEvent.Id).ValueGeneratedNever();
        builder.Property(workflowEvent => workflowEvent.TraceParent).HasMaxLength(128);
        builder.Property(workflowEvent => workflowEvent.TraceState).HasMaxLength(512);
        builder.HasIndex(workflowEvent => new { workflowEvent.EventType, workflowEvent.CorrelationKey, workflowEvent.PublishedAt });

        // The retention deletes the events that were published first.
        builder.HasIndex(workflowEvent => workflowEvent.PublishedAt);
    }
}
