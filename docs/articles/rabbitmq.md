# RabbitMQ

`Varig.RabbitMq` connects Varig's [messaging](messaging.md) to RabbitMQ. It sends the messages of the outbox to RabbitMQ, and it gives the events in your application's queue to `ReceiveEventAsync`, which wakes the runs that wait for them.

## Register the transport

Install `Varig.RabbitMq`, then call `UseRabbitMq` in `AddVarig`:

```csharp
using Varig;
using Varig.RabbitMq;

builder.Services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .AddMessage<SendWelcomeEmail>()
    .AddEvent<EmailDelivered>(delivered => delivered.CustomerId)
    .UseNpgsql<AppDbContext>()
    .UseRabbitMq(rabbit =>
    {
        rabbit.ConnectionString = builder.Configuration.GetConnectionString("rabbitmq");
        rabbit.QueueName = "onboarding";
        rabbit.Receive<EmailDelivered>();
    }));
```

`ConnectionString` is an AMQP URI, such as `amqp://user:password@localhost:5672/`. Without it, Varig uses the `IConnection` in your services. Aspire's `builder.AddRabbitMQClient("rabbitmq")` registers one.

| Setting | Default | What it does |
| --- | --- | --- |
| `ConnectionString` | `null` | The broker to connect to. `null` uses the registered `IConnection`. |
| `QueueName` | `null` | Your application's queue. Required when you receive events. |
| `PrefetchCount` | 16 | How many messages the broker gives each instance before it acknowledges one. |
| `RetryDelay` | 1 second | How long an instance waits before it returns an event that it could not store. |

## Send messages

Each message goes to a durable fanout exchange that has the message's name, as `AddMessage` registered it: `SendWelcomeEmail` in the example. Varig declares the exchange before its first send. Bind the queue of the service that handles the message to that exchange.

The relay waits until RabbitMQ confirms that it stored the message. Then it removes the message from the outbox:

- **No queue yet.** Varig sends with the *mandatory* flag, so RabbitMQ returns a message that reaches no queue. The message stays in the outbox, and the relay tries again after one second, then two, up to five minutes. Deploy the service that handles the message, and the messages that waited go out.
- **A broker error.** The message stays in the outbox, and the relay tries again in the same way.

A message has these properties:

| Property | Value |
| --- | --- |
| Body | The message as JSON (`OutgoingMessage.Payload`). |
| `message-id` | `{WorkflowId}:{Name}`, the same on each attempt, so the consumer can drop a second delivery. |
| `type` | The message's name. |
| `content-type` | `application/json` |
| `delivery-mode` | 2: RabbitMQ keeps the message on disk. |
| `timestamp` | When the run sent the message, in seconds. |
| `varig-workflow-id` header | The run that sent the message. |
| `traceparent`, `tracestate` headers | The trace of the relay's span `send {message}`, when [tracing](monitoring.md#traces) is on. The service that receives the message continues the run's trace. |

## Receive events

`QueueName` is your application's queue: a durable quorum queue. All instances of the application share it, and RabbitMQ gives each message to one of them. For each event that `Receive<T>()` registers, Varig binds the queue to a durable fanout exchange that has the event's name, as `AddEvent` registered it: `EmailDelivered` in the example. Varig declares the queue, the exchanges and the bindings when the application starts.

To send an event to the application, publish it to the exchange of the event's name, with a message id. The body is the event as JSON, as `VarigBuilder.JsonSerializerOptions` reads it (camelCase by default). Varig reads the correlation key with the selector of `AddEvent`, and gives the event to `ReceiveEventAsync` with the message id. The store keeps one event for each message id, so a second delivery of the same message wakes nothing.

When the message has a `traceparent` header, the delivery's span continues that trace, and the run that takes the event links to it. See [Monitoring](monitoring.md#traces).

The queue's consumer is part of the background worker: with `WorkerEnabled = false`, the instance receives no events. When RabbitMQ is not reachable at start, the consumer tries again after one second, then two, up to 30 seconds. After it started, the RabbitMQ client reconnects by itself.

The application does not start when an event of `Receive<T>()` has no correlation key, or when two events have the same name.

## Messages that fail

Each queue has an error queue, `{QueueName}.error`, such as `onboarding.error`. Varig declares it, and RabbitMQ moves the messages that Varig rejects to it:

| What happened | What Varig does |
| --- | --- |
| The body is not JSON, is the JSON `null`, or does not fit the event type | Moves it to the error queue |
| The correlation key is `null`, or its selector throws | Moves it to the error queue |
| The event [starts a run](messaging.md#start-a-run-with-an-event), but gives no valid id or input | Moves it to the error queue |
| The message came from an exchange of no event that the application receives | Moves it to the error queue |
| The store failed | Waits, then returns the message to the queue |
| The instance stopped while it handled the message | Leaves it to RabbitMQ, which gives it to another instance |

RabbitMQ adds an `x-death` header to a message in the error queue: it holds the exchange that the message came from. After you fixed the cause, move the messages back to the queue, for example with *Move messages* in the management UI.

When the store fails, the instance waits `RetryDelay`, then returns the message to the front of the queue. The wait doubles with each delivery of the same message, up to five minutes, so a store that is down gets few tries. An instance handles one message at a time, so the other messages wait too.

In RabbitMQ 4, a quorum queue moves a message to the error queue after 20 deliveries that an instance did not settle, for example because the instance crashed while it handled the message. A return after a store failure does not count.

## Test without RabbitMQ

`WorkflowTestHost` records the messages that runs send, and its `ReceiveEventAsync` receives an event as the queue's consumer does. Leave `UseRabbitMq` out of the test host's configuration: it replaces the recording transport. See [Testing](testing.md#test-messages).
