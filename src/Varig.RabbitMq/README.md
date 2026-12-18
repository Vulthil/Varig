# Varig.RabbitMq

Connects [Varig](https://www.nuget.org/packages/Varig)'s messaging to RabbitMQ. It sends the messages that workflow runs save in the outbox, and it wakes runs with the events in your application's queue.

```shell
dotnet add package Varig.RabbitMq --prerelease
```

## Register the transport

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

Without a `ConnectionString`, Varig uses the `IConnection` in your services, for example from Aspire's `AddRabbitMQClient`.

## What it adds

- **Sends with publisher confirms.** Each message goes to a durable fanout exchange named after the message. A message stays in the outbox until RabbitMQ stored it, and a message that reaches no queue stays too, until a queue is bound.
- **One queue per application.** Varig binds your queue to an exchange per event that you receive, and gives each event to `ReceiveEventAsync`. A second delivery of a message wakes nothing.
- **An error queue.** A message that is not an event moves to `{QueueName}.error`. An event that the store could not save returns to the queue after a delay.
- **Traces across services.** A message carries the run's trace in its `traceparent` header, and a received event continues the trace of its message.

## Learn more

- [RabbitMQ](https://vulthil.github.io/Varig/main/articles/rabbitmq.html): the exchanges, the queues, and what happens to a message that fails.
- [Messaging](https://vulthil.github.io/Varig/main/articles/messaging.html): the outbox, the relay, and events from a broker.
- [Documentation](https://vulthil.github.io/Varig/) and [source code](https://github.com/Vulthil/Varig)
