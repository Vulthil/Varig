using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Varig.EntityFrameworkCore.Rows;

internal sealed class OutboxMessageRowConfiguration : IEntityTypeConfiguration<OutboxMessageRow>
{
    public void Configure(EntityTypeBuilder<OutboxMessageRow> builder)
    {
        builder.ToTable("varig_outbox");
        builder.HasKey(message => message.Id);
        builder.Property(message => message.LeaseOwner).HasMaxLength(256);
        builder.HasIndex(message => message.DueAt);
    }
}
