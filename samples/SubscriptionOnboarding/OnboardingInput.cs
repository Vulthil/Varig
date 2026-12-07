namespace Onboarding;

/// <summary>The input of a <see cref="SubscriptionOnboarding"/> run.</summary>
/// <param name="OrderId">The order that bought the subscription.</param>
/// <param name="CustomerId">The customer who subscribes.</param>
/// <param name="Plan">The subscription plan, such as <c>pro</c>.</param>
/// <param name="TrialPeriod">
/// How long the trial lasts. It is part of the input, not read from configuration in the workflow, so every replay of
/// the run uses the value that the run started with.
/// </param>
public sealed record OnboardingInput(string OrderId, string CustomerId, string Plan, TimeSpan TrialPeriod);
