# Cancellation

A business process sometimes must stop before its end: the customer cancels the order while it waits for payment. `IWorkflowClient.CancelAsync` cancels a run. The run undoes the steps that ran, with its [compensation](compensation.md), and ends as `Canceled`.

## Cancel a run

```csharp
var canceled = await client.CancelAsync("trip-42", reason: "The customer canceled the trip.");
```

`CancelAsync` returns `true` when the run was unfinished, so the cancel reached it. It returns `false` when no run has the id or the run has finished. Any instance can cancel a run, also one without a worker.

The cancel does not stop the run at once. The store saves a cancel request, and the run takes it at its next durable operation. A second cancel of the run returns `true`, but the first request and its reason stay.

## Where the run takes the cancel

- A parked run wakes at once: a run that waits for a timer, an event, a child or the retry of a step.
- A run that executes reads the cancel request when it renews its lease, every third of `LeaseDuration` (100 seconds by default). A run that parks first wakes again at once.
- A step that runs when the cancel comes runs to its end, and the journal saves its result. The cancel does not cancel the step's `CancellationToken`.

The run takes the cancel at its first durable operation that the journal holds no result for: a step, timer, event wait, wait for a child, or send. There, the operation throws `WorkflowCanceledException`, and its `Reason` gives the reason of the request. The operations before it replay from the journal as usual, so every replay of the run throws at the same operation.

## A canceled run compensates by itself

When `WorkflowCanceledException` leaves `RunAsync`, Varig runs the undo actions that have not run yet, newest first, as for a failing run. Then the run ends as `WorkflowStatus.Canceled`. The run's `Error` has the type `Varig.WorkflowCanceledException` and a message with the reason. So the workflow needs no `try` and `catch` to undo its steps:

```csharp
public sealed class TripBooking(IFlights flights, IHotels hotels) : Workflow<TripInput, TripResult>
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
            step => hotels.CancelAsync(hotelId, step.IdempotencyKey, step.CancellationToken));

        await context.WaitForEventAsync<PaymentReceived>("payment", input.OrderId, TimeSpan.FromDays(3));
        return TripResult.Booked;
    }
}
```

A cancel while the run waits for the payment runs `cancel-hotel` and then `cancel-flight`, and the run is `Canceled`. When an undo action fails for good, the run fails with `CompensationFailedException`, as a failing run does.

## Catch the cancel to clean up

The run takes the cancel once per execution. After it, durable operations run as usual, so a `catch` can run cleanup steps, wait, or start a child. A workflow that catches the cancel and returns a result completes:

```csharp
try
{
    await context.WaitForEventAsync<PaymentReceived>("payment", input.OrderId, TimeSpan.FromDays(3));
}
catch (WorkflowCanceledException exception)
{
    await compensation.CompensateAsync();
    await context.StepAsync(
        "notify-customer",
        step => email.SendCanceledAsync(input.CustomerId, exception.Reason, step.IdempotencyKey, step.CancellationToken));
    return TripResult.Canceled;
}
```

Undo actions never take the cancel. A run that undoes its steps after a failure runs its undo actions to the end, and fails as before.

## Children

- A cancel of a run also cancels its unfinished children, and their children, with the same reason. A child with a cancel request of its own keeps that request.
- A child that a workflow starts after it caught the cancel is not canceled, so cleanup code can run children.
- When a run ends as `Canceled`, Varig also cancels its children that are still unfinished.
- A parent that waits for a canceled child gets `ChildWorkflowFailedException`. Its `Error` has the type `Varig.WorkflowCanceledException`. See [Child workflows](child-workflows.md#when-the-child-fails).

## Rules

- A message that the run [sent](messaging.md) before the cancel stays in the outbox, and the relay sends it.
- An instance that cannot execute the run's workflow or [version](concepts.md#workflow-versions) parks the run for a minute, with or without a cancel request. The cancel waits for an instance that can execute the run.
- `GetRunAsync` shows a cancel request before the run takes it: `CancelRequestedAt` gives the time of the request, and `CancelReason` its reason.

## Test a cancel

`WorkflowTestHost.CancelAsync` cancels a run, then executes the due runs until no run is due:

```csharp
await host.StartAsync<TripBooking>("trip-42", input);
await host.CancelAsync("trip-42", "The customer canceled the trip.");

var run = await host.GetRunAsync("trip-42");
Assert.Equal(WorkflowStatus.Canceled, run.Status);
```
