namespace Onboarding;

/// <summary>The settings in the <c>Onboarding</c> configuration section.</summary>
public sealed class OnboardingOptions
{
    /// <summary>Gets or sets how long the trial of a new subscription lasts.</summary>
    public TimeSpan TrialPeriod { get; set; } = TimeSpan.FromDays(14);
}
