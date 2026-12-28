# Concepts

This article shows the workflow API and how runs start. The [SubscriptionOnboarding sample](https://github.com/Vulthil/Varig/tree/main/samples/SubscriptionOnboarding) shows it in a complete application.

## A workflow is a class

A workflow derives from `Workflow<TInput, TResult>` and overrides `RunAsync`. The workflow reaches the engine only through the `IWorkflowContext` it receives.

```csharp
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
            return OnboardingResult.TimedOut;
        }

        await context.SleepAsync("trial-period", TimeSpan.FromDays(14));

        return OnboardingResult.Completed;
    }
}
```

After a crash, another instance runs `RunAsync` again from the top. This is a *replay*. A completed step returns its saved result and does not run again.

`Workflow<TInput, TResult>` derives from the non-generic `Workflow`, and only it can. Each Varig method that takes a workflow type, such as `StartAsync<TWorkflow>`, has the constraint `where TWorkflow : Workflow`, so the compiler rejects a class that is not a workflow. A generic method of your own that passes a workflow type on to Varig needs the same constraint.

## Register and start workflows

Register each workflow in `AddVarig`. A storage provider adds its store in the same call. [PostgreSQL](postgresql.md) and [SQL Server](sqlserver.md) show how to keep runs in your own database.

```csharp
services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .AddEvent<ProvisionConfirmed>("provision-confirmed")
    .UseNpgsql<AppDbContext>());
```

The store saves a name for the workflow of each run and for each event type. A parked run finds both by that name. The name is the class name by default. If you rename a class while runs are parked, register it under its old name: `AddWorkflow<SubscriptionSignup>("SubscriptionOnboarding")`.

Start runs and publish events with `IWorkflowClient`:

```csharp
await client.StartAsync<SubscriptionOnboarding>("onboarding-42", new OnboardingInput(customerId, orderId));
await client.PublishEventAsync("service-7", new ProvisionConfirmed());
```

You choose the workflow id. It contains no `:`, because Varig builds the id of a [child workflow](child-workflows.md) from the parent's id, a `:` and the child's name. If you start the same id again, you get the existing run, so a retry never starts a second run. If that run is a run of another workflow, `StartAsync` throws an `InvalidOperationException`.

`StartAsync` stores the run in a transaction of its own. To store a run in the same `SaveChanges` as your own data, so both commit or neither does, add it to your `DbContext` with `IDbContextWorkflowStarter`: see [Start a run with your own data](postgresql.md#start-a-run-with-your-own-data).

To decide on a run now and start it later, for example from an outbox of your own, build it with `IWorkflowRunFactory` and start it with `StartRunAsync`:

```csharp
var run = runFactory.CreateRun<SubscriptionOnboarding>("onboarding-42", new OnboardingInput(customerId, orderId));
// Later, on any instance:
await client.StartRunAsync(run);
```

The run keeps the time and the trace of the moment you built it. You can serialize it with System.Text.Json in between: its JSON stays readable from one Varig version to the next.

Read a run with `GetRunAsync`, and the result of a completed run with `GetResultAsync`:

```csharp
var run = await client.GetRunAsync("onboarding-42");
if (run?.Status == WorkflowStatus.Completed)
{
    var result = await client.GetResultAsync<OnboardingResult>("onboarding-42");
}
```

The store keeps the result as JSON, written with `VarigBuilder.JsonSerializerOptions`: the web defaults, with camelCase names. `GetResultAsync` reads it with the same settings. `JsonSerializer.Deserialize` with its own defaults leaves the properties of a record result empty.

In a .NET host, such as an ASP.NET Core application or a worker service, `AddVarig` adds a background worker that executes the runs. The worker leases the runs that are due. It runs each one until the run completes, fails or parks. A store failure never fails a run: the engine stops, and the run resumes from its journal on its next lease.

- When the worker finds no due run, it looks again after `PollingInterval` (one second by default). With `UseNpgsql`, a new run or an event wakes it at once: see [Wake-ups](postgresql.md#wake-ups).
- It executes at most `MaxConcurrentRuns` runs at the same time (10 by default). It leases a run only when it can start it at once.
- While a run executes, the engine renews its lease every third of `LeaseDuration` (five minutes by default), so a step can run longer than the lease. When the engine cannot renew the lease before it expires, or another instance took the run over, it cancels the step's `CancellationToken` and stops the run. Pass the token to the calls the step makes.

To execute runs yourself, for example from a scheduled function, turn the worker off and call `WorkflowEngine.ExecuteDueRunsAsync`:

```csharp
services.AddVarig(varig => varig.WorkerEnabled = false);

await engine.ExecuteDueRunsAsync(maxCount: 10, cancellationToken);
```

Varig keeps every time to the microsecond, which is the precision PostgreSQL and most other databases store. A replay therefore reads the same `context.Now` from the store as the first execution saw.

## How long services live

Varig makes one dependency injection scope for each *execution* of a run. An execution goes from the moment a worker takes the run until the run parks or finishes. The workflow and its scoped services, such as your `DbContext`, come from that scope:

- The steps of one execution share the same scoped services.
- When the run parks, the scope ends. A timer, a wait for an event, and the delay before a retry all park the run. The next execution makes a new workflow object and new scoped services, perhaps on another instance.
- So keep no state in a field of the workflow or in a scoped service. A replay does not have it. Return it from the step, and the journal keeps it.

A `DbContext` that steps share also shares its tracked changes. When one step fails before it saves, its changes are still there, and `SaveChangesAsync` in the next step of the same execution saves them too. To give each step a `DbContext` of its own, register it with `AddDbContextFactory`, and make one inside the step:

```csharp
public sealed class CloseAccount(IDbContextFactory<AppDbContext> databases) : Workflow<string, bool>
{
    public override async Task<bool> RunAsync(string accountId, IWorkflowContext context)
    {
        await context.StepAsync("close", async step =>
        {
            await using var database = await databases.CreateDbContextAsync(step.CancellationToken);
            var account = await database.Accounts.SingleAsync(row => row.Id == accountId, step.CancellationToken);
            account.Closed = true;
            await database.SaveChangesAsync(step.CancellationToken);
        });
        return true;
    }
}
```

`AddDbContextFactory` registers the scoped `AppDbContext` too, so the rest of your application does not change.

## Every durable operation has a name

Steps, timers, event waits and child workflows each take a name. The journal saves each result under the workflow id and that name. Because the name identifies the operation, and its position does not, you can add or move an operation while runs are parked.

- A name is unique within a run.
- A name never changes after runs use it.
- A name contains no `:`.

Run one durable operation at a time: await each one before you start the next. If two run at the same time, for example with `Task.WhenAll` over two steps, the run fails.

A name is a string or an enum member. An enum member journals under its member name, so `OnboardingStep.Charge` and `"Charge"` are the same operation.

```csharp
await context.StepAsync(OnboardingStep.Charge, step => payments.ChargeAsync(input.OrderId, step.IdempotencyKey, step.CancellationToken));
```

## Steps run at least once

A step can finish its work and then crash before the journal saves its result. The replay then runs the step again. Pass `StepContext.IdempotencyKey` to the downstream service, so that it can ignore the second call. The key is `{WorkflowId}:{StepName}`, and it is the same on every attempt and every replay.

`StepContext` also gives the attempt number (1 for the first attempt) and a cancellation token.

## Retry policies

A step without a policy uses `VarigBuilder.DefaultRetryPolicy`. It is `RetryPolicy.None` unless you change it. To retry a step, pass a `RetryPolicy`:

| Policy | Behavior |
| --- | --- |
| `RetryPolicy.None` | One attempt. A failure fails the step. |
| `RetryPolicy.Fixed(4, TimeSpan.FromSeconds(5))` | Four attempts, with 5 seconds between attempts. |
| `RetryPolicy.Exponential(5)` | Five attempts. The delay starts at 1 second, doubles after each failure, and stops at 10 minutes. |

To retry only some exceptions, set `ShouldRetry`:

```csharp
var policy = RetryPolicy.Exponential(maxAttempts: 5) with
{
    ShouldRetry = exception => exception is HttpRequestException or TimeoutException,
};
```

A failed attempt with a retry left parks the run until the delay has passed, so a long delay holds no instance. When the last attempt fails, the step throws `StepFailedException`. The exception gives the step name, the number of attempts and the stored `WorkflowError`. Catch it to complete the run with a failure result. An uncaught one fails the run.

A `WorkflowError` keeps the exception's type, its message and its stack trace. The journal keeps it for each failed step, and a failed or canceled run keeps the error that ended it in `WorkflowRun.Error`. The stack trace is there to find the cause. A replay never reads it.

## Undo completed steps

When a step fails for good, the steps that already ran may need to be undone. After each step, add an *undo action* to a `Compensation`:

```csharp
var compensation = new Compensation(context);

var chargeId = await context.StepAsync("charge", step => payments.ChargeAsync(input.OrderId, step.IdempotencyKey, step.CancellationToken));
compensation.Add("refund", step => payments.RefundAsync(chargeId, step.IdempotencyKey, step.CancellationToken));
```

`CompensateAsync` runs the undo actions newest first, each as a step under its own name. When an exception leaves `RunAsync`, Varig runs them by itself before it fails the run. See [Compensation](compensation.md).

## Child workflows

A workflow can start another workflow as its *child*. `RunChildAsync` starts the child and waits for its result. `StartChildAsync` starts the child and returns at once, so children can run at the same time:

```csharp
var shipping = await context.StartChildAsync<Shipping, string>("shipping", new ShippingInput(input.OrderId));
var invoiceId = await context.RunChildAsync<Invoicing, string>("invoicing", new InvoiceInput(input.OrderId));
var shipmentId = await shipping.GetResultAsync();
```

A child is a run of its own, with the id `{ParentId}:{ChildName}`. A failed child throws `ChildWorkflowFailedException` in the parent. See [Child workflows](child-workflows.md).

## Cancel a run

`IWorkflowClient.CancelAsync` cancels a run and its unfinished children:

```csharp
await client.CancelAsync("onboarding-42", reason: "The customer canceled the order.");
```

The run takes the cancel at its next durable operation, which throws `WorkflowCanceledException`. A step that runs finishes first. When the exception leaves `RunAsync`, Varig runs the undo actions and the run ends as `Canceled`. See [Cancellation](cancellation.md).

## Finished runs are deleted

The worker deletes a run and its journal 30 days after the run finished. `FinishedRunRetention` changes the period, and `null` keeps runs forever. To delete one finished run at once, for example to erase personal data, call `IWorkflowClient.DeleteRunAsync`. See [Retention](retention.md).

## Monitor runs

Varig reports traces and metrics to OpenTelemetry. Add `VarigTelemetry.ActivitySourceName` and `VarigTelemetry.MeterName` to your OpenTelemetry setup. Each execution of a run is a span in the trace that started the run, also days later. A message that the run sends carries that trace to the service that receives it. See [Monitoring](monitoring.md).

## Timers and events park the run

`SleepAsync` parks the run in the database until the duration has passed. Nothing stays in memory, so a wait of days is safe.

`WaitForEventAsync<TEvent>` parks the run until an event of that type with the same *correlation key* arrives. A correlation key is a string that both sides know, such as an order id. It returns `null` when the timeout passes first. An event that arrives after the run starts, but before the run waits, is kept, so the wait still finds it. To let the event itself start the run, register it with [`StartOnEvent`](messaging.md#start-a-run-with-an-event).

A stored event wins over the timeout. A wait with a timeout of `TimeSpan.Zero` therefore takes an event that is already stored, and returns `null` at once when there is none. Use it to look for an event without waiting.

A run never misses an event because the clocks of two servers differ: the database counts the runs, and each event remembers the newest run at the time it arrived. Still keep the clocks in sync, for example with NTP. When the server that starts a new run has a clock that is behind, the run can take an event with the same key that arrived just before the run started.

## Wait for any of several events

`WaitForAnyEventAsync` parks the run until one of the events that you list arrives. Each event has its own type and correlation key. The result is the event itself, so a `switch` on the type tells which one came. It is `null` when the timeout passes first:

```csharp
var outcome = await context.WaitForAnyEventAsync(
    "payment-outcome",
    [
        ExpectedEvent.Of<PaymentReceived>(input.OrderId),
        ExpectedEvent.Of<PaymentRefused>(input.OrderId),
    ],
    timeout: TimeSpan.FromDays(3));

return outcome switch
{
    PaymentReceived received => $"paid {received.Amount}",
    PaymentRefused refused => $"refused: {refused.Reason}",
    _ => "timed out",
};
```

The run takes one event. When several of them arrived before the wait, it takes the one that was published first. The others stay stored, so a later wait of the run can take them. A loop can thus take events that come in any order. Give each wait of the loop its own name:

```csharp
OrderPlaced? order = null;
PaymentReceived? payment = null;
var number = 0;
while (order is null || payment is null)
{
    number++;
    switch (await context.WaitForAnyEventAsync(
        $"event-{number}",
        [ExpectedEvent.Of<OrderPlaced>(input.OrderId), ExpectedEvent.Of<PaymentReceived>(input.OrderId)],
        timeout: TimeSpan.FromDays(3)))
    {
        case OrderPlaced placed:
            order = placed;
            break;
        case PaymentReceived received:
            payment = received;
            break;
        default:
            return "timed out";
    }
}
```

Each wait adds an entry to the journal, and a replay reads the whole journal. So use such a loop for tens of events in one run, not for thousands. [Sagas](sagas.md) shows a complete example.

The journal keeps the name of the event with the event, because a replay needs the name to find the type. This gives two rules for a change while runs are parked:

- When you rename an event class, register its old name with `AddEvent<PaymentReceived>("OldName")` in `AddVarig`.
- When you change a wait from `WaitForEventAsync` to `WaitForAnyEventAsync` or back, or remove an event type from the list, a run that took its event there already fails on its next replay. So give the workflow a [new version](#workflow-versions): keep the old wait for the older runs, and give the new wait a new name.

## Send messages

`SendAsync` sends a message to another service. The store saves it in an outbox, in the same transaction as the journal entry, and the relay of the worker sends it to the broker. A replay never sends it again:

```csharp
await context.SendAsync("welcome-email", new SendWelcomeEmail(input.CustomerId, input.Email));
```

Register each message type with `AddMessage<T>()` in `AddVarig`. To wake runs with events from a broker, register the correlation key of the event with `AddEvent<T>(e => e.Key)`, and give each event to `IWorkflowClient.ReceiveEventAsync`. See [Messaging](messaging.md).

## Code outside a step is deterministic

A replay must make the same decisions as the first run. So code outside a step reads time and ids from the context, and does I/O only inside a step:

| Use | Instead of |
| --- | --- |
| `context.Now` | `DateTimeOffset.UtcNow` or `DateTime.Now` |
| `context.NewGuid("invoice-id")` | `Guid.NewGuid()` |

`NewGuid(name)` derives the id from the workflow id and the name. The same run and name always give the same id, in any order and after any redeploy.

The [`Varig.Analyzers`](analyzers.md) package warns when workflow code reads the clock, makes a new id or a random number, or does I/O outside a step. The [determinism rules](determinism.md) list everything that code outside a step must not do, and explain how to change a workflow while runs are parked.

## Workflow versions

A deploy changes the code of parked runs too. To keep the path of the runs that started before a change, give the workflow a new version, and branch on the run's version:

```csharp
[WorkflowVersion(2)]
public sealed class SubscriptionOnboarding : Workflow<OnboardingInput, OnboardingResult>
{
    public override async Task<OnboardingResult> RunAsync(OnboardingInput input, IWorkflowContext context)
    {
        if (context.WorkflowVersion >= 2)
        {
            // The new path. Runs of version 1 never take it.
        }

        // ...
    }
}
```

A run keeps the version that it started on for its whole life. A workflow without the attribute is version 1. [Change a workflow while runs are parked](determinism.md#change-a-workflow-while-runs-are-parked) explains when you need a version and how to remove an old one.
