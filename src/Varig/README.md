# Varig

Durable execution for .NET. Write a multi-step business process as one plain C# method. If the process crashes, restarts or is redeployed mid-way, it resumes where it stopped. Varig keeps its state in your own EF Core database: no extra cluster, sidecar or cloud service.

This is the core package: workflows, the engine, the client, and the background worker. Add a store too: `Varig.Npgsql` for PostgreSQL, or `Varig.SqlServer` for SQL Server and Azure SQL. Each brings this package with it.

```shell
dotnet add package Varig.Npgsql --prerelease
dotnet add package Varig.Analyzers --prerelease
```

## Write a workflow

A workflow is a class. Each durable operation has a name that never changes:

```csharp
using Varig;

public sealed class SubscriptionOnboarding(IProvisioning provisioning, IPayments payments)
    : Workflow<OnboardingInput, OnboardingResult>
{
    public override async Task<OnboardingResult> RunAsync(OnboardingInput input, IWorkflowContext context)
    {
        var serviceId = await context.StepAsync(
            "provision",
            step => provisioning.ProvisionAsync(input.CustomerId, step.IdempotencyKey, step.CancellationToken),
            RetryPolicy.Exponential(maxAttempts: 5));

        await context.StepAsync(
            "charge",
            step => payments.ChargeAsync(input.OrderId, step.IdempotencyKey, step.CancellationToken));

        var confirmed = await context.WaitForEventAsync<ProvisionConfirmed>(
            "provision-confirmed", correlationKey: serviceId, timeout: TimeSpan.FromHours(2));
        if (confirmed is null)
        {
            return OnboardingResult.ProvisioningTimedOut;
        }

        await context.SleepAsync("trial-period", TimeSpan.FromDays(14));
        return OnboardingResult.Completed;
    }
}
```

- The journal saves the result of each step. After a crash, the workflow runs again from the top, and a completed step returns its saved result.
- A step can run more than once, so give `step.IdempotencyKey` to the services it calls.
- `SleepAsync` and `WaitForEventAsync` park the run in the database, so a wait of days is safe. `WaitForAnyEventAsync` waits for the first of several events.
- Code outside a step must make the same decisions on every run: read the time from `context.Now`, and do I/O only inside a step.
- To change a workflow while runs of it are parked, give it a new version with `[WorkflowVersion(2)]` and branch on `context.WorkflowVersion`. Each run keeps the version that it started on.
- To undo completed steps when a later step fails, add an undo action to a `Compensation` after each step. Varig runs them newest first, each as a step.
- To stop a run before its end, call `IWorkflowClient.CancelAsync`. The run takes the cancel at its next durable operation, runs its undo actions, and ends as `Canceled`.
- To see runs in OpenTelemetry, add `VarigTelemetry.ActivitySourceName` and `VarigTelemetry.MeterName` to your tracing and metrics. Every execution of a run shows in the trace that started it.
- The worker deletes a finished run 30 days after it ends (`FinishedRunRetention`). To delete one finished run at once, for example to erase personal data, call `IWorkflowClient.DeleteRunAsync`.
- To start another workflow as a child, call `RunChildAsync`. To run children at the same time, start each one with `StartChildAsync` and await their results later.
- To send a message to another service, call `SendAsync`. The message saves in an outbox in your database, and the worker sends it through your `IMessageTransport`. `IWorkflowClient.ReceiveEventAsync` wakes runs with events from a broker, and `StartOnEvent` in `AddVarig` lets an event start a run.

## Register and start

```csharp
builder.Services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .UseNpgsql<AppDbContext>());
```

`AddVarig` also adds a background worker that executes the runs. Start runs and publish events with `IWorkflowClient`:

```csharp
await client.StartAsync<SubscriptionOnboarding>($"onboarding-{order.Id}", input);
await client.PublishEventAsync(serviceId, new ProvisionConfirmed(serviceId));
```

## Learn more

- [Getting started](https://vulthil.github.io/Varig/main/articles/getting-started.html): a small application, step by step.
- [Concepts](https://vulthil.github.io/Varig/main/articles/concepts.html) and [determinism rules](https://vulthil.github.io/Varig/main/articles/determinism.html).
- [Source code and issues](https://github.com/Vulthil/Varig).
