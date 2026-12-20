using Microsoft.Extensions.Options;
using Varig;

namespace Onboarding;

/// <summary>The HTTP endpoints that start onboarding runs, confirm services and show where a run is.</summary>
public static class OnboardingEndpoints
{
    public static IEndpointRouteBuilder MapOnboardingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/onboardings", StartAsync);
        endpoints.MapGet("/onboardings/{orderId}", GetAsync);

        // The provisioning system calls this endpoint when a service is live. In this sample, you call it yourself.
        endpoints.MapPost("/services/{serviceId}/confirmation", ConfirmAsync);
        return endpoints;
    }

    private static async Task<IResult> StartAsync(
        StartOnboardingRequest request,
        IWorkflowClient client,
        IOptions<OnboardingOptions> options,
        CancellationToken cancellationToken)
    {
        var input = new OnboardingInput(request.OrderId, request.CustomerId, request.Plan, options.Value.TrialPeriod);

        // The order id gives the workflow id, so a client that posts the same order again gets the same run.
        var run = await client.StartAsync<SubscriptionOnboarding>(WorkflowId(request.OrderId), input, cancellationToken);
        return Results.Accepted($"/onboardings/{request.OrderId}", await OnboardingStatus.FromAsync(run, client, cancellationToken));
    }

    private static async Task<IResult> GetAsync(string orderId, IWorkflowClient client, CancellationToken cancellationToken)
    {
        var run = await client.GetRunAsync(WorkflowId(orderId), cancellationToken);
        return run is null ? Results.NotFound() : Results.Ok(await OnboardingStatus.FromAsync(run, client, cancellationToken));
    }

    private static async Task<IResult> ConfirmAsync(string serviceId, IWorkflowClient client, CancellationToken cancellationToken)
    {
        await client.PublishEventAsync(serviceId, new ProvisionConfirmed(serviceId), cancellationToken);
        return Results.Accepted();
    }

    private static string WorkflowId(string orderId) => $"onboarding-{orderId}";
}
