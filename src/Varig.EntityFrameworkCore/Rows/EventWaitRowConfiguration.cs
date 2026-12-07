using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Varig.EntityFrameworkCore.Rows;

internal sealed class EventWaitRowConfiguration : IEntityTypeConfiguration<EventWaitRow>
{
    public void Configure(EntityTypeBuilder<EventWaitRow> builder)
    {
        builder.ToTable("varig_event_waits");
        builder.HasKey(wait => new { wait.WorkflowId, wait.Name });
        builder.HasIndex(wait => new { wait.EventType, wait.CorrelationKey });
        builder.HasOne<WorkflowRunRow>().WithMany().HasForeignKey(wait => wait.WorkflowId).OnDelete(DeleteBehavior.Cascade);
    }
}
