namespace Onboarding;

/// <summary>The body of <c>POST /onboardings</c>.</summary>
public sealed record StartOnboardingRequest(string OrderId, string CustomerId, string Plan);
