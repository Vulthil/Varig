using Varig.Shared;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class RelayTests
{
    private const string WelcomePayload = """{"accountId":"account-1","email":"ada@example.com"}""";

    private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(1);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheRelaySendsTheMessagesThatAreDueWhenItStarts()
    {
        // Arrange
        var transport = new SignalingTransport();
        await using var harness = CreateHarness(transport);
        await StoredMessages.SaveAsync(harness.Store, ExecutionHarness.Start, "WelcomeEmail", WelcomePayload);

        // Act
        await harness.Relay.StartAsync(_cancellationToken);
        var sent = await transport.WaitForMessageAsync(_cancellationToken);
        await harness.Relay.StopAsync(_cancellationToken);

        // Assert
        sent.Message.ShouldBe(new WelcomeEmail("account-1", "ada@example.com"));
    }

    [Fact]
    public async Task TheRelaySendsAMessageAtOnceWhenARunOnThisInstanceSendsIt()
    {
        // Arrange
        var transport = new SignalingTransport();
        await using var harness = CreateHarness(transport);
        await harness.Relay.StartAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);
        await harness.Client.StartAsync<SignupWorkflow>("signup-1", new SignupInput("account-1", "ada@example.com"), _cancellationToken);

        // Act
        await harness.Engine.ExecuteDueRunsAsync(1, _cancellationToken);
        var sent = await transport.WaitForMessageAsync(_cancellationToken);
        await harness.Relay.StopAsync(_cancellationToken);

        // Assert
        sent.MessageId.ShouldBe("signup-1:welcome");
        harness.Store.MessageAcquisitions.ShouldBe(2);
    }

    [Fact]
    public async Task TheRelayLooksForDueMessagesAgainAfterThePollingInterval()
    {
        // Arrange
        var transport = new SignalingTransport();
        await using var harness = CreateHarness(transport);
        await harness.Relay.StartAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);
        await StoredMessages.SaveAsync(harness.Store, ExecutionHarness.Start, "WelcomeEmail", WelcomePayload);

        // Act
        harness.TimeProvider.Advance(PollingInterval);
        var sent = await transport.WaitForMessageAsync(_cancellationToken);
        await harness.Relay.StopAsync(_cancellationToken);

        // Assert
        sent.MessageId.ShouldBe("signup-9:welcome");
        harness.Store.MessageAcquisitions.ShouldBe(2);
    }

    [Fact]
    public async Task TheRelayTriesAgainAfterThePollingIntervalWhenThePickupFails()
    {
        // Arrange
        var transport = new SignalingTransport();
        await using var harness = CreateHarness(transport);
        await StoredMessages.SaveAsync(harness.Store, ExecutionHarness.Start, "WelcomeEmail", WelcomePayload);
        harness.Store.FailMessageAcquisitions(1);
        await harness.Relay.StartAsync(_cancellationToken);
        await harness.TimeProvider.WaitForTimerAsync(PollingInterval, _cancellationToken);

        // Act
        harness.TimeProvider.Advance(PollingInterval);
        var sent = await transport.WaitForMessageAsync(_cancellationToken);
        await harness.Relay.StopAsync(_cancellationToken);

        // Assert
        sent.MessageId.ShouldBe("signup-9:welcome");
        harness.Store.MessageAcquisitions.ShouldBe(2);
    }

    [Fact]
    public async Task ARelayThatIsTurnedOffSendsNothing()
    {
        // Arrange
        await using var harness = new ExecutionHarness(
            varig => varig.AddMessage<WelcomeEmail>().WorkerEnabled = false,
            transport: new SignalingTransport());
        await StoredMessages.SaveAsync(harness.Store, ExecutionHarness.Start, "WelcomeEmail", WelcomePayload);

        // Act
        await harness.Relay.StartAsync(_cancellationToken);
        await harness.Relay.ExecuteTask!.WithinHangGuard();

        // Assert
        harness.Store.MessageAcquisitions.ShouldBe(0);
    }

    [Fact]
    public async Task ARelayWithoutATransportSendsNothing()
    {
        // Arrange
        await using var harness = new ExecutionHarness(varig => varig.AddMessage<WelcomeEmail>());
        await StoredMessages.SaveAsync(harness.Store, ExecutionHarness.Start, "WelcomeEmail", WelcomePayload);

        // Act
        await harness.Relay.StartAsync(_cancellationToken);
        await harness.Relay.ExecuteTask!.WithinHangGuard();

        // Assert
        harness.Store.MessageAcquisitions.ShouldBe(0);
    }

    private static ExecutionHarness CreateHarness(SignalingTransport transport) => new(
        varig => varig.AddWorkflow<SignupWorkflow>().AddMessage<WelcomeEmail>(),
        transport: transport);
}
