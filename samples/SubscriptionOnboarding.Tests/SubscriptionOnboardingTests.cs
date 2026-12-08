using Microsoft.Extensions.DependencyInjection;
using Onboarding.Services;
using Onboarding.Tests.Fakes;
using Varig.Storage;
using Varig.Testing;

namespace Onboarding.Tests;

public sealed class SubscriptionOnboardingTests : IAsyncDisposable
{
    private const string WorkflowId = "onboarding-1001";
    private const string ServiceId = "service-customer-42";
    private const string ChargeIdempotencyKey = "onboarding-1001:charge";

    private static readonly OnboardingInput Input = new("1001", "customer-42", "pro", TimeSpan.FromDays(14));

    private readonly FakeProvisioning _provisioning = new();
    private readonly FakePayments _payments = new();
    private readonly FakeEmailSender _emailSender = new();
    private readonly WorkflowTestHost _host;

    public SubscriptionOnboardingTests() =>
        _host = WorkflowTestHost.Create(
            varig => varig.AddWorkflow<SubscriptionOnboarding>(),
            services => services
                .AddSingleton<IProvisioning>(_provisioning)
                .AddSingleton<IPayments>(_payments)
                .AddSingleton<IEmailSender>(_emailSender));

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task AConfirmedServiceGetsTheTrialEndingEmailWhenTheTrialEnds()
    {
        // Arrange
        await _host.StartAsync<SubscriptionOnboarding>(WorkflowId, Input, CancellationToken);
        await _host.PublishEventAsync(ServiceId, new ProvisionConfirmed(ServiceId), CancellationToken);

        // Act
        await _host.AdvanceTimeAsync(Input.TrialPeriod, CancellationToken);

        // Assert
        (await _host.GetResultAsync<OnboardingResult>(WorkflowId, CancellationToken)).ShouldBe(OnboardingResult.Completed);
        _emailSender.TrialEndingSentTo.ShouldBe(["customer-42"]);
    }

    [Fact]
    public async Task TheTrialEndingEmailWaitsForTheWholeTrial()
    {
        // Arrange
        await _host.StartAsync<SubscriptionOnboarding>(WorkflowId, Input, CancellationToken);
        await _host.PublishEventAsync(ServiceId, new ProvisionConfirmed(ServiceId), CancellationToken);

        // Act
        await _host.AdvanceTimeAsync(Input.TrialPeriod - TimeSpan.FromSeconds(1), CancellationToken);

        // Assert
        (await _host.GetRunAsync(WorkflowId, CancellationToken)).Status.ShouldBe(WorkflowStatus.Parked);
        _emailSender.TrialEndingSentTo.ShouldBeEmpty();
    }

    [Fact]
    public async Task AServiceThatIsNotConfirmedInTwoHoursIsRefundedAndDeprovisioned()
    {
        // Arrange
        await _host.StartAsync<SubscriptionOnboarding>(WorkflowId, Input, CancellationToken);

        // Act
        await _host.AdvanceTimeAsync(TimeSpan.FromHours(2), CancellationToken);

        // Assert
        (await _host.GetResultAsync<OnboardingResult>(WorkflowId, CancellationToken))
            .ShouldBe(OnboardingResult.ProvisioningTimedOut);
        _payments.Refunded.ShouldBe(["1001"]);
        _provisioning.Deprovisioned.ShouldBe([ServiceId]);
    }

    [Fact]
    public async Task ATrialEndingEmailThatFailsForGoodNeitherRefundsTheOrderNorDeprovisionsTheService()
    {
        // Arrange
        _emailSender.Unavailable = true;
        await _host.StartAsync<SubscriptionOnboarding>(WorkflowId, Input, CancellationToken);
        await _host.PublishEventAsync(ServiceId, new ProvisionConfirmed(ServiceId), CancellationToken);
        await _host.AdvanceTimeAsync(Input.TrialPeriod, CancellationToken);

        // Act
        for (var retry = 1; retry < 5; retry++)
        {
            await _host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), CancellationToken);
        }

        // Assert
        (await _host.GetRunAsync(WorkflowId, CancellationToken)).Status.ShouldBe(WorkflowStatus.Failed);
        _payments.Refunded.ShouldBeEmpty();
        _provisioning.Deprovisioned.ShouldBeEmpty();
    }

    [Fact]
    public async Task ADeclinedChargeIsNotRetriedAndTheServiceIsDeprovisioned()
    {
        // Arrange
        _payments.DeclineCharges = true;

        // Act
        await _host.StartAsync<SubscriptionOnboarding>(WorkflowId, Input, CancellationToken);

        // Assert
        (await _host.GetResultAsync<OnboardingResult>(WorkflowId, CancellationToken)).ShouldBe(OnboardingResult.PaymentFailed);
        _payments.ChargeIdempotencyKeys.ShouldBe([ChargeIdempotencyKey]);
        _provisioning.Deprovisioned.ShouldBe([ServiceId]);
    }

    [Fact]
    public async Task AChargeThatFailsDuringAnOutageIsRetriedWithTheSameIdempotencyKey()
    {
        // Arrange
        _payments.ChargeOutages = 1;
        await _host.StartAsync<SubscriptionOnboarding>(WorkflowId, Input, CancellationToken);

        // Act
        await _host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), CancellationToken);

        // Assert
        _payments.ChargeIdempotencyKeys.ShouldBe([ChargeIdempotencyKey, ChargeIdempotencyKey]);
        _provisioning.Deprovisioned.ShouldBeEmpty();
        (await _host.GetRunAsync(WorkflowId, CancellationToken)).Status.ShouldBe(WorkflowStatus.Parked);
    }

    [Theory]
    [InlineData(CrashPoint.BeforeSave, 2)]
    [InlineData(CrashPoint.AfterSave, 1)]
    public async Task ACrashDuringTheChargeChargesAgainOnlyWhenTheJournalHasNoResult(CrashPoint crashPoint, int expectedCharges)
    {
        // Arrange
        _host.SimulateCrash("charge", crashPoint);

        // Act
        var run = await _host.StartAsync<SubscriptionOnboarding>(WorkflowId, Input, CancellationToken);

        // Assert
        run.Status.ShouldBe(WorkflowStatus.Parked);
        _payments.ChargeIdempotencyKeys.Count.ShouldBe(expectedCharges);
        _payments.ChargeIdempotencyKeys.ShouldAllBe(key => key == ChargeIdempotencyKey);
    }
}
