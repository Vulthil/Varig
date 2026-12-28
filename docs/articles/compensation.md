# Compensation

A business process often changes other systems step by step: it reserves a flight, books a hotel, and then charges a card. When the charge fails for good, the process must undo the steps that already ran. This is *compensation*. A `Compensation` keeps an *undo action* for each completed step and runs them, newest first, when a later step fails.

## Add an undo action after each step

Create one `Compensation` for the run. After a step completes, add the undo action for it. The undo action can use the step's result.

```csharp
public sealed class TripBooking(IFlights flights, IHotels hotels, IPayments payments)
    : Workflow<TripInput, TripResult>
{
    public override async Task<TripResult> RunAsync(TripInput input, IWorkflowContext context)
    {
        var compensation = new Compensation(context);

        var flightId = await context.StepAsync(
            "book-flight",
            step => flights.BookAsync(input.Flight, step.IdempotencyKey, step.CancellationToken));
        compensation.Add(
            "cancel-flight",
            step => flights.CancelAsync(flightId, step.IdempotencyKey, step.CancellationToken));

        var hotelId = await context.StepAsync(
            "book-hotel",
            step => hotels.BookAsync(input.Hotel, step.IdempotencyKey, step.CancellationToken));
        compensation.Add(
            "cancel-hotel",
            step => hotels.CancelAsync(hotelId, step.IdempotencyKey, step.CancellationToken),
            RetryPolicy.Exponential(maxAttempts: 5));

        try
        {
            await context.StepAsync(
                "charge",
                step => payments.ChargeAsync(input.OrderId, step.IdempotencyKey, step.CancellationToken));
        }
        catch (StepFailedException)
        {
            await compensation.CompensateAsync();
            return TripResult.PaymentFailed;
        }

        return TripResult.Booked;
    }
}
```

When the charge fails for good, `CompensateAsync` runs `cancel-hotel` and then `cancel-flight`.

## An undo action is a step

Each undo action runs as a step under its own name:

- It runs at least once. Give `step.IdempotencyKey` to the service, so that the service can ignore a second call. The key is `{WorkflowId}:{UndoName}`, such as `trip-42:cancel-hotel`.
- It retries by its own retry policy. Without one, it uses `VarigBuilder.DefaultRetryPolicy`.
- The journal saves its result. A crash during compensation replays the run, and an undo action that completed does not run again.

You write the name of each undo action. Like every other durable operation, the name is unique within the run and contains no `:`. `Add` reserves the name at once, so a clash fails the run when the workflow adds the undo action, not later when it compensates. An enum member can name an undo action, as in `compensation.Add(TripStep.CancelHotel, ...)`.

## A failing run compensates by itself

When an exception leaves `RunAsync`, Varig runs the undo actions that have not run yet, newest first, and then fails the run. So you need no `try` and `catch` to undo the steps of a run that fails:

| The workflow | Undo actions that run |
| --- | --- |
| Catches the failure and calls `CompensateAsync` | All of them, once. `CompensateAsync` removes them, so a rethrow does not run them again. |
| Catches the failure and completes the run | None. The workflow handled the failure. |
| Does not catch the failure, or rethrows it | All of them, before Varig fails the run. |

A [canceled](cancellation.md) run runs them the same way, before it ends as `Canceled`.

## Clear the undo actions where the process is final

After some point, the steps that ran must stay. For example, a subscription is live after the provisioning system confirms it, and a later email that fails must not refund the customer. Call `Clear` at that point. It removes the undo actions added so far, so neither `CompensateAsync` nor a failing run runs them.

```csharp
var confirmation = await context.WaitForEventAsync<ProvisionConfirmed>(
    "provision-confirmed", correlationKey: serviceId, timeout: TimeSpan.FromHours(2));
if (confirmation is null)
{
    await compensation.CompensateAsync();
    return OnboardingResult.ProvisioningTimedOut;
}

compensation.Clear();
await context.StepAsync("welcome-email", step => email.SendWelcomeAsync(input.CustomerId, step.IdempotencyKey, step.CancellationToken));
```

## Undo with a message to another service

Some steps can be undone only by another service, and you reach it with a [message](messaging.md). An undo action cannot send one: it is a step, and a step cannot start another durable operation. `SendAsync` inside an undo action throws an `InvalidOperationException`, so the undo action fails.

Send the message in workflow code instead. Catch the exception, send the message, and throw the exception again:

```csharp
await context.SendAsync("reserve-stock", new ReserveStock(input.OrderId));
try
{
    await context.StepAsync(
        "charge",
        step => payments.ChargeAsync(input.OrderId, step.IdempotencyKey, step.CancellationToken));
}
catch
{
    await context.SendAsync("release-stock", new ReleaseStock(input.OrderId));
    throw;
}
```

- The `catch` also runs when the run is [canceled](cancellation.md), and Varig then runs the undo actions that you added to a `Compensation`.
- The message goes through the outbox, so a crash does not lose it, and a replay does not send it again.
- `SendAsync` returns when the message is in the outbox, not when the other service has undone its work. When the run must know that, wait for a reply with `WaitForEventAsync` before the `throw`.
- Messages have [no order](messaging.md#delivery). The other service can get `ReleaseStock` before `ReserveStock`, so it must handle that.

## When an undo action fails

When an undo action fails for good, the other undo actions still run. Then compensation throws `CompensationFailedException`. Its `Failures` gives the `StepFailedException` of each failed undo action. When Varig compensates a failing run by itself, the exception that left `RunAsync` is the `InnerException`, and the run fails with a message that names both.

A failed undo action leaves a system that compensation did not undo. Give undo actions a retry policy that outlasts a short outage, and watch for runs that fail with `CompensationFailedException`.

## Rules for undo actions

- Add an undo action in workflow code, never inside a step. A completed step does not run again on a replay, so it would not add its undo action again.
- To undo a step that can fail after it has changed something, add the undo action before the step. The undo action must then handle the case where there is nothing to undo.
- A run can have more than one `Compensation`. `CompensateAsync` and `Clear` act only on the undo actions of their own `Compensation`. A failing run runs the undo actions of every `Compensation`, newest first.
- An undo action cannot start a durable operation, such as `SendAsync`. See [Undo with a message to another service](#undo-with-a-message-to-another-service).
- An undo action is step code, so the [analyzers](analyzers.md) do not report the clock, new ids, random numbers or I/O inside it.

The [SubscriptionOnboarding sample](https://github.com/Vulthil/Varig/tree/main/samples/SubscriptionOnboarding) refunds and deprovisions with a `Compensation`, and clears it when the service is live.
