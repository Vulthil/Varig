# Messaging

A workflow sends commands to other services through a message broker, and those services reply with events that wake the workflow. Varig does both through your own database:

- `SendAsync` saves a message in the *outbox*: a table in your database that holds the messages to send. The message and the journal entry save in one transaction, so a crash never loses a message and a replay never sends it again.
- The *relay*, a part of the background worker, sends the messages in the outbox to the broker through an `IMessageTransport`.
- `IWorkflowClient.ReceiveEventAsync` stores an event from the broker and wakes the runs that wait for it.

A transport package connects Varig to a broker: [RabbitMQ](rabbitmq.md) sends the messages and receives the events for you. For another broker, [write a transport](#write-a-transport) of a few lines.

An application on [Vulthil.SharedKernel](https://github.com/Vulthil/Vulthil.SharedKernel) gets two more packages from that repository. [`Vulthil.Varig`](https://vulthil.github.io/Vulthil.SharedKernel/main/articles/packages/vulthil-varig.html) starts a workflow with the save of a command, and lets domain events start or wake workflows. [`Vulthil.Varig.Messaging`](https://vulthil.github.io/Vulthil.SharedKernel/main/articles/packages/vulthil-varig-messaging.html) is a transport that sends the messages and receives the events through the `Vulthil.Messaging` bus.

## Send a message

```csharp
public sealed class SubscriptionOnboarding : Workflow<OnboardingInput, OnboardingResult>
{
    public override async Task<OnboardingResult> RunAsync(OnboardingInput input, IWorkflowContext context)
    {
        await context.SendAsync("welcome-email", new SendWelcomeEmail(input.CustomerId, input.Email));

        var delivered = await context.WaitForEventAsync<EmailDelivered>(
            "email-delivered", correlationKey: input.CustomerId, timeout: TimeSpan.FromHours(1));

        return delivered is null ? OnboardingResult.EmailNotDelivered : OnboardingResult.Completed;
    }
}
```

The send is a durable operation, so its name follows the [naming rules](concepts.md#every-durable-operation-has-a-name): unique within the run, no `:`, and never changed after runs use it. An enum member can name it.

Register each message type in `AddVarig`. The outbox saves the message with this name, and a relay on any instance finds the type by it:

```csharp
services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .AddMessage<SendWelcomeEmail>()
    .UseNpgsql<AppDbContext>());
```

`AddMessage<T>()` uses the class name. `AddMessage<T>("Email.SendWelcome")` uses a name of your choice, so the name can stay after a class rename. A send of a type that is not registered fails the run.

## Delivery

- **At least once.** The relay removes a message from the outbox after the transport took it. A crash between the two sends the message again. Each message has a stable id, `{WorkflowId}:{Name}`, such as `onboarding-42:welcome-email`. Give it to the broker as the message id, so a consumer can drop a second delivery.
- **No order.** Messages can arrive in another order than the run sent them. When the order matters, wait for a reply before you send the next message.
- **Retries.** When the transport throws, the message stays in the outbox. The relay tries again after one second, and doubles the delay after each failure, up to five minutes. The outbox keeps the number of attempts and the last error.
- **Rolling deploys.** A message whose name an instance does not know waits a minute, because another instance may know it.

## The relay

`AddVarig` registers the relay with the worker. A run that sends a message wakes the relay on its own instance at once. The relays of other instances find the message every `PollingInterval`.

The relay needs an `IMessageTransport`. Without one, the messages stay in the outbox, where an instance that has a transport sends them. `WorkerEnabled = false` turns the relay off too. Then call `WorkflowEngine.SendDueMessagesAsync` yourself, for example from a scheduled function.

The EF Core store keeps the outbox in the `varig_outbox` table. `modelBuilder.ApplyVarig()` maps it, so add a migration after you update Varig.

## Write a transport

A transport hands one message to the broker. Throw when the broker did not take it, and the relay tries again later:

```csharp
public sealed class ServiceBusTransport(ServiceBusClient client) : IMessageTransport
{
    public async Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        await using var sender = client.CreateSender(message.MessageName);
        await sender.SendMessageAsync(
            new ServiceBusMessage(message.Payload) { MessageId = message.MessageId, Subject = message.MessageName },
            cancellationToken);
    }
}
```

```csharp
services.AddSingleton<IMessageTransport, ServiceBusTransport>();
```

`OutgoingMessage` gives the message in two forms:

| Property | What it is |
| --- | --- |
| `MessageId` | `{WorkflowId}:{Name}`. The same on each attempt, so a consumer can drop a second delivery. |
| `WorkflowId` | The run that sent the message. |
| `MessageName` | The name the message type has in `AddMessage`. |
| `MessageType`, `Message` | The message as an object, for a client that serializes it itself. |
| `Payload` | The message as JSON, serialized with `VarigBuilder.JsonSerializerOptions`. |
| `CreatedAt` | When the run sent the message. |

The relay's span `send {message}` is `Activity.Current` while `SendAsync` runs. Write its trace context in the message's headers, for example with `DistributedContextPropagator.Current.Inject`, so the service that receives the message continues the run's trace. See [Monitoring](monitoring.md#traces).

## Wake runs with events from the broker

On RabbitMQ, `Receive<T>()` in `UseRabbitMq` does the steps below for you: see [Receive events](rabbitmq.md#receive-events).

Tell Varig how to read the correlation key from an event:

```csharp
services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .AddEvent<EmailDelivered>(delivered => delivered.CustomerId)
    .UseNpgsql<AppDbContext>());
```

In the consumer of your broker, give each event to `ReceiveEventAsync`, with the broker's id of the message:

```csharp
public sealed class EmailDeliveredConsumer(IWorkflowClient client)
{
    public Task HandleAsync(EmailDelivered delivered, string messageId, CancellationToken cancellationToken) =>
        client.ReceiveEventAsync(delivered, messageId, cancellationToken);
}
```

The store keeps one event for each message id, so a second delivery of the same message wakes nothing and stores nothing. Pass `null` when the message has no id: then each call stores a new event. The event stores the trace of `Activity.Current`, so call `ReceiveEventAsync` while the span of the delivery is current: the run that takes the event links to it. An event type without a correlation key in `AddVarig` throws `InvalidOperationException`.

`PublishEventAsync` still takes the key as an argument, for events from your own code.

## Start a run with an event

`StartOnEvent` makes an event start a run, when no run has the id yet. The correlation key of the event becomes the run's id and its input:

```csharp
services.AddVarig(varig => varig
    .AddWorkflow<OrderSaga>()
    .AddEvent<OrderConfirmed>(confirmed => confirmed.OrderId)
    .AddEvent<OrderPaid>(paid => paid.OrderId)
    .StartOnEvent<OrderConfirmed, OrderSaga>()
    .StartOnEvent<OrderPaid, OrderSaga>()
    .UseNpgsql<AppDbContext>());
```

Choose the form that fits your workflow:

| Form | The run's id | The run's input |
| --- | --- | --- |
| `StartOnEvent<OrderPaid, OrderSaga>()` | The correlation key | The correlation key. The workflow's input is a `string`, or `AddVarig` throws. |
| `StartOnEvent<OrderPaid, OrderSaga>(paid => new OrderInput(paid.OrderId))` | The correlation key | What the selector makes from the event |
| `StartOnEvent<OrderPaid, OrderSaga>(paid => $"order-{paid.OrderId}", paid => new OrderInput(paid.OrderId))` | What the first selector reads | What the second selector makes |

The correlation key is the one that the selector in `AddEvent` reads. For `PublishEventAsync`, it is the key that you pass.

It works for `ReceiveEventAsync`, and so for each transport, and for `PublishEventAsync`. [Sagas](sagas.md) shows a workflow that takes such events in any order.

- **The workflow still waits for the event.** Varig stores the run first, and then the event. The run takes the event at its wait, as it takes every other event.
- **Only the first event gives the input.** Make the input from data that each of the events has, such as the order id.
- **An event for a finished run starts nothing, and no run takes it.** When such an event still needs an action, such as the refund of a late payment, let the run [wait for it before it ends](sagas.md#wait-for-an-event-that-comes-too-late). After [retention](retention.md) deletes the run, an event with its id starts a new run.
- **A failure loses no event.** When the store fails between the run and the event, `ReceiveEventAsync` throws and the broker delivers the event again. The run exists then, and gets its event. After an exception from `PublishEventAsync`, call it again.
- **A bad event throws `ArgumentException`, and Varig does not store it.** An event is bad when a selector throws or returns `null`, when the id is empty or contains `:`, when the input is not the workflow's input, or when a run of another workflow has the id. RabbitMQ moves such an event to the [error queue](rabbitmq.md#messages-that-fail).
- **One event can start several workflows.** Call `StartOnEvent` for each workflow, with ids that differ, such as `order-42` and `invoice-42`. Only one of them can use the correlation key as its id.
- **Add `StartOnEvent` before the events come.** During a rolling deploy, an instance of the old version stores the event but starts no run, and a run that starts later does not take that event.

## Test messages

`WorkflowTestHost` records the messages that runs send in `SentMessages`, and its `ReceiveEventAsync` receives an event as a consumer does. See [Testing](testing.md#test-messages).
