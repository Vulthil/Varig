# Monitoring

Varig reports traces and metrics through the .NET `ActivitySource` and `Meter`, and logs through `ILogger`. OpenTelemetry collects all three, so you see a run in the same tools as the rest of your application. The core needs no OpenTelemetry package.

## Turn it on

Add Varig's activity source and meter to your OpenTelemetry setup. `VarigTelemetry` gives their names:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddSource(VarigTelemetry.ActivitySourceName))
    .WithMetrics(metrics => metrics
        .AddMeter(VarigTelemetry.MeterName));
```

Without these lines, Varig creates no spans and records no metrics.

## Traces

A run can execute many times over days: once for each lease, until it completes, fails or parks. Varig keeps every execution in the trace that started the run:

- **The start.** `StartAsync` creates a span `start {workflow}` of kind `Producer`. The run stores its trace context: `WorkflowRun.TraceParent` and `TraceState`. A start in an HTTP request is therefore a child of the request's span. When an event [starts the run](messaging.md#start-a-run-with-an-event), the start is a child of the span that published or received the event.
- **Each execution.** The worker creates a span `execute {workflow}` of kind `Consumer` for each execution, with the start as its parent. So the executions of a run show under the request that started it, also when they run days later on another instance.
- **Each step attempt.** A step creates a span `step {name}` for each attempt, as a child of its execution. A failed attempt has the status `Error` and the exception. The calls that the step makes, such as HTTP calls, show under it.
- **A child run.** Its start is a span `start {workflow}` in its parent's execution, so the child's executions show in the parent's trace.
- **A message.** The outbox message stores the trace context of the execution that sent it. The relay creates a span `send {message}` of kind `Producer` for each try, as a child of that execution. The span is current while the transport sends, so the transport can pass it on: Varig.RabbitMq writes it in the message's `traceparent` and `tracestate` headers, and the service that receives the message continues the run's trace.
- **An event.** `PublishEventAsync` creates a span `publish {event}` of kind `Producer`. The event stores the trace context of the code that published it, or that gave it to `ReceiveEventAsync`. The execution that takes the event has a *link* to that trace: a pointer to a span of another trace. So you go from the code that published the event to the run that it woke, and the run stays in the trace that started it.
- **A delivery from RabbitMQ.** Varig.RabbitMq creates a span `receive {event}` of kind `Consumer` for each delivery, with the trace in the message's `traceparent` header as its parent. When you also turn on the spans of RabbitMQ.Client (`AddSource("RabbitMQ.Client.*")`), the receive span is a child of its delivery span.

A transactional start with `IDbContextWorkflowStarter` creates no start span. The run stores the trace context of the code that adds it. A run without a stored trace context, such as one stored before Varig traced, executes in the trace of the code that executes it.

The spans have these tags:

| Tag | On | Value |
| --- | --- | --- |
| `varig.workflow.name` | `start`, `execute`, `step` | The registered name of the workflow |
| `varig.workflow.id` | `start`, `execute`, `step`, `send` | The run's id |
| `varig.workflow.version` | `execute` | The version that the run started on |
| `varig.execution.outcome` | `execute` | `completed`, `failed`, `canceled`, `parked` or `interrupted` |
| `varig.step.name` | `step` | The step's name |
| `varig.step.attempt` | `step` | The attempt, from 1 |
| `varig.message.name` | `send` | The name the message type has in `AddMessage` |
| `varig.message.id` | `send`, `receive` | The message's id |
| `varig.event.name` | `publish`, `receive` | The name the event type has in `AddEvent` |
| `varig.event.correlation_key` | `publish` | The event's correlation key |
| `error.type` | a failed span | The full name of the exception type |

An execution is `interrupted` when it stopped before it finished or parked: the store failed, the instance lost the lease, or the host stopped. A failed run and an interruption by the store or a lost lease mark the span as an error. A canceled run and a shutdown do not.

A failed try to send a message is an error too, as is a publish that the store refused. A delivery is an error when the consumer moved it to the error queue, or returned it to the queue because the store failed.

## Metrics

| Metric | Type | Unit | Tags | What it measures |
| --- | --- | --- | --- | --- |
| `varig.run.finished` | Counter | `{run}` | `varig.workflow.name`, `varig.run.status` | The runs that completed, failed or were canceled |
| `varig.run.duration` | Histogram | `s` | `varig.workflow.name`, `varig.run.status` | The time from the creation of a run to its finish, with buckets from a second to a month |
| `varig.execution.duration` | Histogram | `s` | `varig.workflow.name`, `varig.execution.outcome` | The time of one execution |
| `varig.execution.active` | UpDownCounter | `{execution}` | `varig.workflow.name` | The executions in progress on this instance |
| `varig.step.duration` | Histogram | `s` | `varig.workflow.name`, `error.type` when it failed | The time of one attempt of a step |
| `varig.message.sent` | Counter | `{message}` | `varig.message.name`, `error.type` when it failed | Each try of the relay to hand an outbox message to the transport |

`varig.run.status` is `completed`, `failed` or `canceled`. The metrics do not tag the run's id or the step's name, so that the number of time series stays small. A span has both.

Some alerts to start with:

- `varig.run.finished` with `varig.run.status = failed` goes up.
- `varig.message.sent` with an `error.type` goes up: the broker is down, and messages wait in the outbox.
- `varig.execution.duration` with `varig.execution.outcome = interrupted` goes up: the database fails, or instances lose their leases.

When you register `IMeterFactory`, as the .NET host does, Varig creates its meter with it. Otherwise it creates a meter of its own.

## Logs

Varig logs through `ILogger`, under categories that start with `Varig`. Every log has an event id:

| Event | Level | What happened |
| --- | --- | --- |
| 1 | Warning | An attempt of a step failed. |
| 2 | Error | A run failed. |
| 3 | Error | A run needs a workflow that this instance has not registered. The run waits a minute. |
| 4 | Warning | This instance lost the lease of a run, so another instance can take it over. |
| 5 | Error | A run stopped because the store failed. It resumes on its next lease. |
| 6 | Warning | The engine could not renew the lease of a run. It tries again. |
| 7 | Error | The worker could not lease due runs. It tries again after `PollingInterval`. |
| 8 | Error | The worker could not execute a run. |
| 9 | Warning | The due-run signal failed. The worker polls. |
| 10 | Warning | A run started on a newer version of its workflow than this instance has. It waits for an instance that knows the version. |
| 11 | Error | A run started on a version below the workflow's `MinimumVersion`. It waits until a deploy supports the version again. |
| 12 | Warning | A failed run runs its undo actions. |
| 13 | Warning | The relay could not send an outbox message. It tries again later. |
| 14 | Warning | An outbox message has a name that this instance does not know. It waits a minute. |
| 15 | Error | The relay could not lease the due messages. |
| 16 | Information | A canceled run runs its undo actions. |
| 17 | Information | A run was canceled. |
| 18 | Warning | The engine could not read the cancel request of a run. It reads it again at the next lease renewal. |
| 19 | Information | The [retention](retention.md) deleted finished runs and events. |
| 20 | Warning | The retention could not delete. It tries again an hour later. |
