using Microsoft.Extensions.DependencyInjection;
using Varig.Messaging;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class EventRegistryTests
{
    [Fact]
    public async Task AnEventTypeHasTheNameItsRegistrationGaveIt()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig.AddEvent<EmailDelivered>("Mail.Delivered", delivered => delivered.AccountId));

        // Act
        var name = host.Services.GetRequiredService<IEventRegistry>().GetEventName(typeof(EmailDelivered));

        // Assert
        name.ShouldBe("Mail.Delivered");
    }

    [Fact]
    public async Task AnEventTypeWithoutARegisteredNameHasItsClassName()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(_ => { });

        // Act
        var name = host.Services.GetRequiredService<IEventRegistry>().GetEventName(typeof(EmailDelivered));

        // Assert
        name.ShouldBe("EmailDelivered");
    }

    [Fact]
    public async Task AnEventTypeWithARegisteredSelectorHasACorrelationKey()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig.AddEvent<EmailDelivered>(delivered => delivered.AccountId));

        // Act
        var hasCorrelationKey = host.Services.GetRequiredService<IEventRegistry>().HasCorrelationKey(typeof(EmailDelivered));

        // Assert
        hasCorrelationKey.ShouldBeTrue();
    }

    [Fact]
    public async Task AnEventTypeWithOnlyANameHasNoCorrelationKey()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig => varig.AddEvent<EmailDelivered>("Mail.Delivered"));

        // Act
        var hasCorrelationKey = host.Services.GetRequiredService<IEventRegistry>().HasCorrelationKey(typeof(EmailDelivered));

        // Assert
        hasCorrelationKey.ShouldBeFalse();
    }
}
