using Microsoft.Extensions.DependencyInjection;
using Varig.Messaging;
using Varig.Runtime;
using Varig.Storage;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class MessagingTests
{
    private static readonly SignupInput Signup = new("account-1", "ada@example.com");

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AMessageARunSendsReachesTheTransport()
    {
        // Arrange
        await using var host = MessagingHost.Create();
        var startedAt = host.TimeProvider.GetUtcNow();

        // Act
        await host.StartAsync<SignupWorkflow>("signup-1", Signup, _cancellationToken);

        // Assert
        host.SentMessages.ShouldHaveSingleItem().ShouldBe(new OutgoingMessage
        {
            MessageId = "signup-1:welcome",
            WorkflowId = "signup-1",
            MessageName = "WelcomeEmail",
            MessageType = typeof(WelcomeEmail),
            Message = new WelcomeEmail("account-1", "ada@example.com"),
            Payload = """{"accountId":"account-1","email":"ada@example.com"}""",
            CreatedAt = startedAt,
        });
    }

    [Fact]
    public async Task ReplayingARunDoesNotSendItsMessageAgain()
    {
        // Arrange
        await using var host = MessagingHost.Create();
        await host.StartAsync<SignupWorkflow>("signup-1", Signup, _cancellationToken);

        // Act
        await host.ReceiveEventAsync(new EmailDelivered("account-1", "delivered"), "delivery-1", _cancellationToken);

        // Assert
        (await host.GetResultAsync<string>("signup-1", _cancellationToken)).ShouldBe("delivered");
        host.SentMessages.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(CrashPoint.BeforeSave)]
    [InlineData(CrashPoint.AfterSave)]
    public async Task ACrashWhileTheMessageIsSavedSendsItOnce(CrashPoint point)
    {
        // Arrange
        await using var host = MessagingHost.Create();
        host.SimulateCrash("welcome", point);

        // Act
        await host.StartAsync<SignupWorkflow>("signup-1", Signup, _cancellationToken);

        // Assert
        host.SentMessages.ShouldHaveSingleItem().MessageId.ShouldBe("signup-1:welcome");
    }

    [Fact]
    public async Task ASentMessageIsNotSentAgain()
    {
        // Arrange
        await using var host = MessagingHost.Create();
        await host.StartAsync<SignupWorkflow>("signup-1", Signup, _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(10), _cancellationToken);

        // Assert
        host.SentMessages.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task TheDelayAfterAFailedSendDoublesUpToFiveMinutes()
    {
        // Arrange
        await using var host = MessagingHost.Create(services => services.AddSingleton<IMessageTransport, FailingTransport>());
        var transport = (FailingTransport)host.Services.GetRequiredService<IMessageTransport>();
        transport.Failures = int.MaxValue;
        var startedAt = host.TimeProvider.GetUtcNow();
        await host.StartAsync<SignupWorkflow>("signup-1", Signup, _cancellationToken);

        // Act
        for (var second = 0; second < 900; second++)
        {
            await host.AdvanceTimeAsync(TimeSpan.FromSeconds(1), _cancellationToken);
        }

        // Assert
        transport.Attempts.Select(attempt => (attempt - startedAt).TotalSeconds)
            .ShouldBe([0, 1, 3, 7, 15, 31, 63, 127, 255, 511, 811]);
    }

    [Fact]
    public async Task AFailedSendIsSentWhenTheTransportRecovers()
    {
        // Arrange
        await using var host = MessagingHost.Create(services => services.AddSingleton<IMessageTransport, FailingTransport>());
        var transport = (FailingTransport)host.Services.GetRequiredService<IMessageTransport>();
        transport.Failures = 1;
        await host.StartAsync<SignupWorkflow>("signup-1", Signup, _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromSeconds(1), _cancellationToken);

        // Assert
        transport.Sent.ShouldHaveSingleItem().MessageId.ShouldBe("signup-1:welcome");
    }

    [Fact]
    public async Task AMessageTypeThatIsNotRegisteredFailsTheRun()
    {
        // Arrange
        await using var host = MessagingHost.Create();

        // Act
        var run = await host.StartAsync<UnregisteredMessageWorkflow>("note-1", "hello", _cancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Failed);
        run.Error.ShouldNotBeNull().Type.ShouldBe(typeof(InvalidOperationException).FullName);
        host.SentMessages.ShouldBeEmpty();
    }

    [Fact]
    public async Task AMessageWhoseNameThisInstanceDoesNotKnowWaitsAMinute()
    {
        // Arrange
        await using var host = MessagingHost.Create();
        var now = host.TimeProvider.GetUtcNow();
        await StoredMessages.SaveAsync(host.Store(), now, "RetiredEmail", "{}");

        // Act
        await host.RunUntilIdleAsync(_cancellationToken);

        // Assert
        host.SentMessages.ShouldBeEmpty();
        (await AcquireMessagesAsync(host, now.AddSeconds(59))).ShouldBeEmpty();
        var waiting = (await AcquireMessagesAsync(host, now.AddMinutes(1))).ShouldHaveSingleItem();
        waiting.LastError.ShouldNotBeNull().ShouldContain("RetiredEmail");
    }

    [Fact]
    public async Task SendingDueMessagesWithoutATransportThrows()
    {
        // Arrange
        await using var provider = new ServiceCollection()
            .AddSingleton<IWorkflowStore>(new InMemoryWorkflowStore())
            .AddVarig(_ => { })
            .BuildServiceProvider();
        var engine = provider.GetRequiredService<WorkflowEngine>();

        // Act
        var act = () => engine.SendDueMessagesAsync(10, _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task AReceivedEventWakesTheRunThatWaitsForItsCorrelationKey()
    {
        // Arrange
        await using var host = MessagingHost.Create();
        await host.StartAsync<SignupWorkflow>("signup-1", Signup, _cancellationToken);

        // Act
        var woken = await host.ReceiveEventAsync(new EmailDelivered("account-1", "delivered"), "delivery-1", _cancellationToken);

        // Assert
        woken.ShouldBe(1);
        (await host.GetResultAsync<string>("signup-1", _cancellationToken)).ShouldBe("delivered");
    }

    [Fact]
    public async Task ReceivingTheSameMessageAgainStoresNoSecondEvent()
    {
        // Arrange
        await using var host = MessagingHost.Create();
        await host.StartAsync<SignupWorkflow>("signup-1", Signup, _cancellationToken);
        await host.ReceiveEventAsync(new EmailDelivered("account-1", "delivered"), "delivery-1", _cancellationToken);

        // Act
        await host.ReceiveEventAsync(new EmailDelivered("account-1", "delivered"), "delivery-1", _cancellationToken);

        // Assert
        (await host.Store().FindEventAsync("signup-1", "EmailDelivered", "account-1", _cancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task AnEventReceivedWithoutAMessageIdIsStoredEachTime()
    {
        // Arrange
        await using var host = MessagingHost.Create();
        await host.StartAsync<SignupWorkflow>("signup-1", Signup, _cancellationToken);
        await host.ReceiveEventAsync(new EmailDelivered("account-1", "delivered"), messageId: null, _cancellationToken);

        // Act
        await host.ReceiveEventAsync(new EmailDelivered("account-1", "delivered"), messageId: null, _cancellationToken);

        // Assert
        (await host.Store().FindEventAsync("signup-1", "EmailDelivered", "account-1", _cancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task ReceivingAnEventWithoutARegisteredCorrelationKeyThrows()
    {
        // Arrange
        await using var host = MessagingHost.Create();

        // Act
        var act = () => host.Client.ReceiveEventAsync(new ProvisionConfirmed("active"), "message-1", _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ReceivingAnEventWhoseCorrelationKeyIsNullThrowsArgumentException()
    {
        // Arrange
        await using var host = MessagingHost.Create();

        // Act
        var act = () => host.Client.ReceiveEventAsync(new EmailDelivered(null!, "delivered"), "message-1", _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task ReceivingAnEventWhoseSelectorThrowsThrowsArgumentException()
    {
        // Arrange
        await using var host = WorkflowTestHost.Create(varig =>
            varig.AddEvent<EmailDelivered>(delivered => delivered.AccountId.Trim()));

        // Act
        var act = () => host.Client.ReceiveEventAsync(new EmailDelivered(null!, "delivered"), "message-1", _cancellationToken);

        // Assert
        (await act.ShouldThrowAsync<ArgumentException>()).InnerException.ShouldBeOfType<NullReferenceException>();
    }

    [Fact]
    public void AMessageIdNeverChangesBetweenVersionsOfVarig()
    {
        // Act
        var messageId = WorkflowContext.GetMessageId("signup-1", "welcome");

        // Assert
        messageId.ShouldBe("signup-1:welcome");
    }

    [Fact]
    public void AReceivedEventIdNeverChangesBetweenVersionsOfVarig()
    {
        // Act
        var eventId = WorkflowContextExtensions.CreateReceivedEventId("EmailDelivered", "delivery-1");

        // Assert
        eventId.ShouldBe(Guid.Parse("f426ed32-f3fe-8d74-85ba-ad02f73df574"));
    }

    private static Task<IReadOnlyList<OutboxMessage>> AcquireMessagesAsync(WorkflowTestHost host, DateTimeOffset now) =>
        host.Store().AcquireDueMessagesAsync("probe", now, TimeSpan.FromMinutes(1), 10, TestContext.Current.CancellationToken);
}
