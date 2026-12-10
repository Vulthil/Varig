using Microsoft.EntityFrameworkCore;
using Varig.EntityFrameworkCore;

namespace Varig.Shared;

internal sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyVarig();
        modelBuilder.Entity<Order>().ToTable("orders");
    }
}
