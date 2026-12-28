using Microsoft.Extensions.DependencyInjection;
using Varig.Tests.Runtime.Fixtures;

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

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AFinishedRunRetentionThatIsNotPositiveIsRejected(int days)
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig.FinishedRunRetention = TimeSpan.FromDays(days));

        // Assert
        act.ShouldThrow<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void FinishedRunsAreKeptForThirtyDaysByDefaultOrForeverWithoutARetention()
    {
        // Arrange
        TimeSpan? byDefault = null;
        TimeSpan? withoutRetention = TimeSpan.Zero;

        // Act
        new ServiceCollection().AddVarig(varig =>
        {
            byDefault = varig.FinishedRunRetention;
            varig.FinishedRunRetention = null;
            withoutRetention = varig.FinishedRunRetention;
        });

        // Assert
        byDefault.ShouldBe(TimeSpan.FromDays(30));
        withoutRetention.ShouldBeNull();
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
    public void AMessageNameThatAnotherTypeHasIsRejected()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig
            .AddMessage<WelcomeEmail>("Mail")
            .AddMessage<UnregisteredMessage>("Mail"));

        // Assert
        act.ShouldThrow<InvalidOperationException>();
    }

    [Fact]
    public void AMessageTypeThatHasAnotherNameIsRejected()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig
            .AddMessage<WelcomeEmail>("Mail")
            .AddMessage<WelcomeEmail>("Post"));

        // Assert
        act.ShouldThrow<InvalidOperationException>();
    }

    [Fact]
    public void AMessageTypeCanBeRegisteredAgainUnderTheSameName()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig
            .AddMessage<WelcomeEmail>()
            .AddMessage<WelcomeEmail>());

        // Assert
        act.ShouldNotThrow();
    }

    [Fact]
    public void AnEventNameRegisteredWithACorrelationKeyIsTaken()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig
            .AddEvent<EmailDelivered>("Mail.Delivered", delivered => delivered.AccountId)
            .AddEvent<ProvisionConfirmed>("Mail.Delivered"));

        // Assert
        act.ShouldThrow<InvalidOperationException>();
    }

    [Fact]
    public void AMissingCorrelationKeyIsRejected()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig.AddEvent<EmailDelivered>(correlationKey: null!));

        // Assert
        act.ShouldThrow<ArgumentNullException>();
    }

    [Fact]
    public void AMissingCorrelationKeyWithANameIsRejected()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig.AddEvent<EmailDelivered>("Mail.Delivered", null!));

        // Assert
        act.ShouldThrow<ArgumentNullException>();
    }

    [Fact]
    public void AnEventStartWithTheCorrelationKeyAsInputIsRejectedWhenTheWorkflowTakesNoString()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig.StartOnEvent<EmailDelivered, OrderWorkflow>());

        // Assert
        act.ShouldThrow<InvalidOperationException>().Message.ShouldContain("StartOnEvent<TEvent, OrderWorkflow>(workflowEvent => ...)");
    }

    [Fact]
    public void AnEventStartWithoutAnInputSelectorIsRejected()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig.StartOnEvent<EmailDelivered, OrderWorkflow>(input: null!));

        // Assert
        act.ShouldThrow<ArgumentNullException>().ParamName.ShouldBe("input");
    }

    [Fact]
    public void AnEventStartWithoutAWorkflowIdSelectorIsRejected()
    {
        // Act
        Action act = () => new ServiceCollection().AddVarig(varig => varig
            .StartOnEvent<EmailDelivered, OrderWorkflow>(workflowId: null!, delivered => delivered));

        // Assert
        act.ShouldThrow<ArgumentNullException>().ParamName.ShouldBe("workflowId");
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
