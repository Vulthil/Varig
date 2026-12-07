using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Varig.EntityFrameworkCore.Rows;

internal sealed class JournalEntryRowConfiguration : IEntityTypeConfiguration<JournalEntryRow>
{
    public void Configure(EntityTypeBuilder<JournalEntryRow> builder)
    {
        builder.ToTable("varig_journal_entries");
        builder.HasKey(entry => new { entry.WorkflowId, entry.Name });
        builder.Property(entry => entry.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(entry => entry.Status).HasConversion<string>().HasMaxLength(16);
        builder.HasOne<WorkflowRunRow>().WithMany().HasForeignKey(entry => entry.WorkflowId).OnDelete(DeleteBehavior.Cascade);
    }
}
