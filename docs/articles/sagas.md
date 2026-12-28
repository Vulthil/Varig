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

An order ships when the customer confirmed it and paid for it. The two events come from two services, so either one can come first. The customer can also cancel. These are the three events, the message that ships the order, and the result:

```csharp
public sealed record OrderConfirmed(string OrderId, string Address);

public sealed record OrderPaid(string OrderId, string PaymentId);

public sealed record OrderCanceled(string OrderId);

public sealed record ShipOrder(string OrderId, string Address);

public enum OrderOutcome
{
    Shipped,
    Canceled,
}
```

Each event has the order id, because the saga finds its events by it. The saga takes the events in a loop:

```csharp
public sealed class OrderSaga(IPayments payments) : Workflow<string, OrderOutcome>
{
    public override async Task<OrderOutcome> RunAsync(string orderId, IWorkflowContext context)
    {
        var compensation = new Compensation(context);
        OrderConfirmed? order = null;
        OrderPaid? payment = null;
        var number = 0;

        void AddRefund(OrderPaid paid) => compensation.Add(
            "refund",
            step => payments.RefundAsync(paid.PaymentId, step.IdempotencyKey, step.CancellationToken),
            RetryPolicy.Exponential(maxAttempts: 10));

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
                    AddRefund(paid);
                    break;
                default:
                    if (payment is null
                        && await context.WaitForEventAsync<OrderPaid>(
                            "late-payment", orderId, timeout: TimeSpan.FromDays(7)) is { } latePayment)
                    {
                        AddRefund(latePayment);
                    }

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
- **The refund has a retry policy.** Without one, a step runs once, so one failed call to the payment service leaves the customer without the refund and [fails the run](compensation.md#when-an-undo-action-fails). Ten attempts cover an outage of about eight minutes.

## Wait for an event that comes too late

An event for a finished run does nothing: Varig stores it, but no run takes it. For the saga above, that would lose money. The customer cancels, the saga ends, and then a payment arrives that was already on its way. Nobody refunds it.

So before a saga ends, wait for each event that must still be undone. That is the `late-payment` wait in the `default` branch. It runs after a cancel and after a timeout, and it refunds a payment that arrives in the next seven days. Choose a timeout that is longer than the slowest payment.

- The run stays open during this wait, so `GetResultAsync` gives the result only after it. When another service must know about the cancel at once, send it a message before the wait.
- A run that fails, or that you cancel with [`CancelAsync`](cancellation.md), ends without this wait. Handle a late payment for such a run outside the saga.

## Let each event start the saga

Register every event that can come first with `StartOnEvent`. The first one starts the run, and the others go to the run that exists. Put the registration in a method of its own, so that the application and the tests use the same one:

```csharp
public static class OrderSagaRegistration
{
    public static VarigBuilder AddOrderSaga(this VarigBuilder varig) => varig
        .AddWorkflow<OrderSaga>()
        .AddMessage<ShipOrder>()
        .AddEvent<OrderConfirmed>(confirmed => confirmed.OrderId)
        .AddEvent<OrderPaid>(paid => paid.OrderId)
        .AddEvent<OrderCanceled>(canceled => canceled.OrderId)
        .StartOnEvent<OrderConfirmed, OrderSaga>()
        .StartOnEvent<OrderPaid, OrderSaga>()
        .StartOnEvent<OrderCanceled, OrderSaga>();
}
```

The correlation key of the event, here the order id, becomes the run's id and its input. When your saga needs another id or input, use [another form of `StartOnEvent`](messaging.md#start-a-run-with-an-event).

A run takes only events that arrive after it was created. So an event that can come first, but does not start the run, is lost for the saga when it does come first. That is why `OrderCanceled` starts the saga too.

The [rules of `StartOnEvent`](messaging.md#start-a-run-with-an-event) say what happens to an event for a finished run, and to an event without a valid id.

## Connect the saga to the broker

The registration above tells Varig what the events mean. It does not bring them in. That is the work of a transport, such as [RabbitMQ](rabbitmq.md):

```csharp
builder.Services.AddVarig(varig => varig
    .AddOrderSaga()
    .UseNpgsql<AppDbContext>()
    .UseRabbitMq(rabbit =>
    {
        rabbit.ConnectionString = builder.Configuration.GetConnectionString("rabbitmq");
        rabbit.QueueName = "orders";
        rabbit.Receive<OrderConfirmed>();
        rabbit.Receive<OrderPaid>();
        rabbit.Receive<OrderCanceled>();
    }));
```

Each `Receive<T>()` brings one event in, and the transport sends `ShipOrder` out. Without a transport, no event comes in, and `ShipOrder` stays in the outbox. For another broker, [write a transport](messaging.md#write-a-transport), and give each event to [`ReceiveEventAsync`](messaging.md#wake-runs-with-events-from-the-broker).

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

After the deadline, the timeout is zero. Such a wait still takes an event that is already stored. It returns `null` at once only when there is none.

## Test the order of the events

`WorkflowTestHost` starts the run from an event, as in production. It needs no broker, so it gets only the registration of the saga. Test each order:

```csharp
await using var host = WorkflowTestHost.Create(
    varig => varig.AddOrderSaga(),
    services => services.AddSingleton<IPayments, FakePayments>());

await host.ReceiveEventAsync(new OrderPaid("order-42", "payment-7"), messageId: "message-1");
await host.ReceiveEventAsync(new OrderConfirmed("order-42", "Main Street 1"), messageId: "message-2");

Assert.Equal(OrderOutcome.Shipped, await host.GetResultAsync<OrderOutcome>("order-42"));
```

Test the late payment too. Here `payments` is the `FakePayments` that the host uses, and it remembers its refunds:

```csharp
await host.ReceiveEventAsync(new OrderConfirmed("order-42", "Main Street 1"), messageId: "message-1");
await host.ReceiveEventAsync(new OrderCanceled("order-42"), messageId: "message-2");
await host.ReceiveEventAsync(new OrderPaid("order-42", "payment-7"), messageId: "message-3");

Assert.Equal(OrderOutcome.Canceled, await host.GetResultAsync<OrderOutcome>("order-42"));
Assert.Equal(["payment-7"], payments.Refunds);
```

When no payment comes, `host.AdvanceTimeAsync(TimeSpan.FromDays(7))` ends the last wait.

## Change a saga while runs are parked

A saga runs for days, so a deploy often finds parked runs. The rules for every workflow apply: give the workflow a new [version](concepts.md#workflow-versions), and keep the old path for the older runs. For the waits, see [the rules for a change](concepts.md#wait-for-any-of-several-events).
