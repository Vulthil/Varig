using System.Text.Json;
using Varig;
using Varig.Storage;

namespace Onboarding;

/// <summary>The body of <c>GET /onboardings/{orderId}</c>: where an onboarding run is.</summary>
/// <param name="WorkflowId">The run's id.</param>
/// <param name="Status">Whether the run is pending, parked, completed or failed.</param>
/// <param name="WakeAt">When a parked run becomes due again, such as the end of the trial.</param>
/// <param name="Result">How a completed run ended.</param>
/// <param name="Error">Why a failed run failed.</param>
public sealed record OnboardingStatus(
    string WorkflowId,
    WorkflowStatus Status,
    DateTimeOffset? WakeAt,
    OnboardingResult? Result,
    WorkflowError? Error)
{
    public static OnboardingStatus From(WorkflowRun run) => new(
        run.Id,
        run.Status,
        run.WakeAt,
        run.Result is { } result ? JsonSerializer.Deserialize<OnboardingResult>(result) : null,
        run.Error);
}
