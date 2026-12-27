# Sagas

A *saga* is a business process that runs for a long time, reacts to events from several services, and undoes its work when a later part fails. In Varig, a saga is a normal workflow. You write no state class and no table of transitions:

| A saga needs | In Varig |
| --- | --- |
| State that survives a crash | Local variables. A replay fills them again from the journal. |
| An event that starts it | [`StartOnEvent`](messaging.md#start-a-run-with-an-event) |
| A reaction to the event that comes next | [`WaitForAnyEventAsync`](concepts.md#wait-for-any-of-several-events), or `WaitForEventAsync` when only one can come |
| A way to match an event to its saga | The run's id, and the correlation key of each wait |
| A timeout | The timeout of each wait |
| Commands to other services | [`SendAsync`](messaging.md#send-a-message) |
| Undo actions | [`Compensation`](compensation.md) |

## Take events in any order

An order ships when the customer confirmed it and paid for it. The two events come from two services, so either one can come first. The customer can also cancel:

```csharp
public sealed class OrderSaga(IPayments payments) : Workflow<string, OrderOutcome>
{
    public override async Task<OrderOutcome> RunAsync(string orderId, IWorkflowContext context)
    {
        var compensation = new Compensation(context);
        OrderConfirmed? order = null;
        OrderPaid? payment = null;
        var number = 0;
        while (order is null || payment is null)
        {
            List<ExpectedEvent> expected = [ExpectedEvent.Of<OrderCanceled>(orderId)];
            if (order is null)
            {
                expected.Add(ExpectedEvent.Of<OrderConfirmed>(orderId));
            }

            if (payment is null)
            {
                expected.Add(ExpectedEvent.Of<OrderPaid>(orderId));
            }

            number++;
            switch (await context.WaitForAnyEventAsync($"event-{number}", expected, timeout: TimeSpan.FromDays(3)))
            {
                case OrderConfirmed confirmed:
                    order = confirmed;
                    break;
                case OrderPaid paid:
                    payment = paid;
                    compensation.Add(
                        "refund",
                        step => payments.RefundAsync(paid.PaymentId, step.IdempotencyKey, step.CancellationToken));
                    break;
                default:
                    await compensation.CompensateAsync();
                    return OrderOutcome.Canceled;
            }
        }

        await context.SendAsync("ship", new ShipOrder(orderId, order.Address));
        return OrderOutcome.Shipped;
    }
}
```

- **The variables are the state.** The list of expected events says which events fit the state. After the payment, the saga no longer expects `OrderPaid`, so a second one cannot disturb it.
- **Each wait has its own name.** The loop puts a number in the name. The journal gets one entry for each event, so this fits tens of events for one saga, not thousands.
- **The `default` branch is the end without a shipment.** The customer canceled, or no event came for three days. `CompensateAsync` refunds the payment, if there was one. When an exception ends the saga, Varig runs the undo actions by itself.

## Let each event start the saga

Register every event that can come first with `StartOnEvent`. The first one starts the run, and the others go to the run that exists:

```csharp
services.AddVarig(varig => varig
    .AddWorkflow<OrderSaga>()
    .AddMessage<ShipOrder>()
    .AddEvent<OrderConfirmed>(confirmed => confirmed.OrderId)
    .AddEvent<OrderPaid>(paid => paid.OrderId)
    .AddEvent<OrderCanceled>(canceled => canceled.OrderId)
    .StartOnEvent<OrderConfirmed, OrderSaga>(confirmed => confirmed.OrderId, confirmed => confirmed.OrderId)
    .StartOnEvent<OrderPaid, OrderSaga>(paid => paid.OrderId, paid => paid.OrderId)
    .StartOnEvent<OrderCanceled, OrderSaga>(canceled => canceled.OrderId, canceled => canceled.OrderId)
    .UseNpgsql<AppDbContext>());
```

A run takes only events that arrive after it was created. So an event that can come first, but does not start the run, is lost for the saga when it does come first. That is why `OrderCanceled` starts the saga too.

The [rules of `StartOnEvent`](messaging.md#start-a-run-with-an-event) say what happens to an event for a finished run, and to an event without a valid id.

## Give the whole saga one deadline

The timeout of a wait starts again at each wait. For one deadline, read the time once at the start, and give each wait the time that is left:

```csharp
var deadline = context.Now + TimeSpan.FromDays(3);

// In the loop:
var left = deadline - context.Now;
var received = await context.WaitForAnyEventAsync(
    $"event-{number}", expected, timeout: left > TimeSpan.Zero ? left : TimeSpan.Zero);
```

`context.Now` gives the same time on each replay, so the deadline never moves.

## Test the order of the events

`WorkflowTestHost` starts the run from an event, as in production. Test each order:

```csharp
await using var host = WorkflowTestHost.Create(
    varig => varig
        .AddWorkflow<OrderSaga>()
        .AddMessage<ShipOrder>()
        .AddEvent<OrderConfirmed>(confirmed => confirmed.OrderId)
        .AddEvent<OrderPaid>(paid => paid.OrderId)
        .StartOnEvent<OrderConfirmed, OrderSaga>(confirmed => confirmed.OrderId, confirmed => confirmed.OrderId)
        .StartOnEvent<OrderPaid, OrderSaga>(paid => paid.OrderId, paid => paid.OrderId),
    services => services.AddSingleton<IPayments, FakePayments>());

await host.ReceiveEventAsync(new OrderPaid("order-42", "payment-7"), messageId: "message-1");
await host.ReceiveEventAsync(new OrderConfirmed("order-42", "Main Street 1"), messageId: "message-2");

Assert.Equal(OrderOutcome.Shipped, await host.GetResultAsync<OrderOutcome>("order-42"));
```

## Change a saga while runs are parked

A saga runs for days, so a deploy often finds parked runs. The rules for every workflow apply: give the workflow a new [version](concepts.md#workflow-versions), and keep the old path for the older runs. For the waits, see [the rules for a change](concepts.md#wait-for-any-of-several-events).
