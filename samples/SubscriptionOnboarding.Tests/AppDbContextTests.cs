using Microsoft.EntityFrameworkCore;

namespace Onboarding.Tests;

public sealed class AppDbContextTests
{
    [Fact]
    public void TheMigrationsMatchTheModel()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost").Options;
        using var context = new AppDbContext(options);

        // Act
        var hasPendingModelChanges = context.Database.HasPendingModelChanges();

        // Assert
        hasPendingModelChanges.ShouldBeFalse("Varig's tables changed. Add a migration to the sample.");
    }
}
