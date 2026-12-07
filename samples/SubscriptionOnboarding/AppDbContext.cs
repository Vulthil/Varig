using Microsoft.EntityFrameworkCore;
using Varig.EntityFrameworkCore;

namespace Onboarding;

/// <summary>The application's database. It maps Varig's tables, so the application's migrations create them.</summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyVarig();
}
