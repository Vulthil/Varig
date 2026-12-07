using Onboarding.Services;

namespace Onboarding.Tests.Fakes;

internal sealed class FakeEmailSender : IEmailSender
{
    public List<string> TrialEndingSentTo { get; } = [];

    public Task SendTrialEndingAsync(string customerId, string plan, string idempotencyKey, CancellationToken cancellationToken)
    {
        TrialEndingSentTo.Add(customerId);
        return Task.CompletedTask;
    }
}
