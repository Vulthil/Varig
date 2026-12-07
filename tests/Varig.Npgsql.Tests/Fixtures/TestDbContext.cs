using Microsoft.EntityFrameworkCore;
using Varig.EntityFrameworkCore;

namespace Varig.Npgsql.Tests.Fixtures;

internal sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyVarig();
}
