using Microsoft.Extensions.DependencyInjection;

namespace Varig.Tests;

public sealed class VarigBuilderTests
{
    [Fact]
    public void ALeaseShorterThanOneSecondIsRejected()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig.LeaseDuration = TimeSpan.FromMilliseconds(999));

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void APollingIntervalThatIsNotPositiveIsRejected()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig.PollingInterval = TimeSpan.Zero);

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void AMaxConcurrentRunsBelowOneIsRejected()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig.MaxConcurrentRuns = 0);

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }
}
