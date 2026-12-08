using Onboarding.Services;

namespace Onboarding.Tests.Fakes;

internal sealed class FakeEmailSender : IEmailSender
{
    public bool Unavailable { get; set; }

    public List<string> TrialEndingSentTo { get; } = [];

    public Task SendTrialEndingAsync(string customerId, string plan, string idempotencyKey, CancellationToken cancellationToken)
    {
        if (Unavailable)
        {
            return Task.FromException(new HttpRequestException("The email service is not available."));
        }

        TrialEndingSentTo.Add(customerId);
        return Task.CompletedTask;
    }
}
