# Testing

The `Varig.Testing` package runs workflows in memory. It has a clock that moves only when the test moves it, and it can simulate a crash between two steps. A test controls everything, and nothing runs in the background.

## Create a host

`WorkflowTestHost` holds an in-memory store, a `FakeTimeProvider` and an engine. Register the workflows and the fakes they use:

```csharp
await using var host = WorkflowTestHost.Create(
    varig => varig.AddWorkflow<SubscriptionOnboarding>(),
    services => services
        .AddSingleton<IProvisioning, FakeProvisioning>()
        .AddSingleton<IPayments, FakePayments>());
```

Every host method that changes something then executes due runs until no run is due. So you can assert at once.

To check what a fake received, keep a reference to it: register an instance, as in [Getting started](getting-started.md#test-it), or resolve it from `host.Services`.

## Start a run

```csharp
var run = await host.StartAsync<SubscriptionOnboarding>("onboarding-42", input);
```

`StartAsync` returns the run as it is after the executions. Its `Status` is `Completed`, `Failed`, `Canceled` or `Parked`. For a completed run, `GetResultAsync` gives the typed result:

```csharp
var result = await host.GetResultAsync<OnboardingResult>("onboarding-42");
```

## Move time

A timer, a wait timeout or a retry delay parks the run. `AdvanceTimeAsync` moves the clock and executes the runs that became due:

```csharp
await host.AdvanceTimeAsync(TimeSpan.FromDays(14));
```

## Test a retry

A failed attempt with a retry left parks the run until the retry delay has passed. Move the clock by the delay to run the next attempt. With `RetryPolicy.Exponential`, the first delay is one second:

```csharp
payments.FailNextCharge = true;
await host.StartAsync<SubscriptionOnboarding>("onboarding-42", input);

await host.AdvanceTimeAsync(TimeSpan.FromSeconds(1));
```

Every attempt of a step gets the same `IdempotencyKey`. A fake that records the keys can check that the downstream service got the same key on each attempt.

## Test a failure

When the last attempt of a step fails, and the workflow does not catch the `StepFailedException`, the run fails. `GetRunAsync` gives the run's status and error:

```csharp
var run = await host.GetRunAsync("onboarding-42");

Assert.Equal(WorkflowStatus.Failed, run.Status);
Assert.Equal("Varig.StepFailedException", run.Error?.Type);
```

The error's message names the step, the number of attempts and the last exception. `GetResultAsync` throws for a run that did not complete, and its message includes the error.

## Publish events

`PublishEventAsync` stores the event and executes the runs it woke:

```csharp
await host.PublishEventAsync("service-7", new ProvisionConfirmed());
```

## Cancel a run

`CancelAsync` [cancels](cancellation.md) a run and its children, and executes the runs it woke. The canceled run runs its undo actions before it ends:

```csharp
await host.CancelAsync("onboarding-42", "The customer canceled the order.");

var run = await host.GetRunAsync("onboarding-42");
Assert.Equal(WorkflowStatus.Canceled, run.Status);
```

## Test messages

The host sends the messages that runs [send](messaging.md) at once, and records them in `SentMessages`, oldest first:

```csharp
await host.StartAsync<SubscriptionOnboarding>("onboarding-42", input);

var sent = Assert.Single(host.SentMessages);
Assert.Equal(new SendWelcomeEmail("42", "ada@example.com"), sent.Message);
```

`ReceiveEventAsync` receives an event as the consumer of a broker does. It reads the correlation key from the event's registration in `AddVarig`, and executes the runs the event woke:

```csharp
await host.ReceiveEventAsync(new EmailDelivered("42"), messageId: "delivery-1");
```

An event that [starts a run](messaging.md#start-a-run-with-an-event) does so in the host too, and the host executes the run. [Sagas](sagas.md#test-the-order-of-the-events) shows a test.

To test a transport that fails, register your own `IMessageTransport` in the services. The host then uses it, and `SentMessages` throws. After a failed send, `AdvanceTimeAsync` moves the clock to the next attempt. A transport package's registration, such as `UseRabbitMq`, also replaces the recording transport, so leave it out of the host's configuration.

## Simulate a crash

`SimulateCrash` makes the next save of an operation's journal entry crash, as if the instance died. The run then resumes from its journal, like after a real crash.

| Crash point | What the replay does |
| --- | --- |
| `CrashPoint.BeforeSave` | The journal has no result, so the step runs again. |
| `CrashPoint.AfterSave` | The journal has the result, so the step does not run again. |

```csharp
host.SimulateCrash("charge", CrashPoint.BeforeSave);
await host.StartAsync<SubscriptionOnboarding>("onboarding-42", input);
// The fake payment service got two charges with the same idempotency key.
```

Use `CrashPoint.BeforeSave` to prove that a step is safe to run twice.

## Test an old version

After you give a workflow a new [version](determinism.md#keep-the-old-path-with-a-workflow-version), parked runs of the old version still take the old path. `StartOnVersionAsync` starts a run on the old version, so a test can check that path:

```csharp
await host.StartOnVersionAsync<SubscriptionOnboarding>("onboarding-42", input, workflowVersion: 1);

Assert.Empty(fraudCheck.Checks);
```

A version that the class does not support, such as one below its `MinimumVersion`, parks the run as it does in production.

## Look inside

`host.GetJournalAsync` gives the journal of a run, one entry per operation name, with its status, attempt number and result.

## What to test

- Every path through the workflow: each outcome and each timeout.
- A `CrashPoint.BeforeSave` crash for every step that changes something outside the workflow, to prove that the step is safe to run twice.
- A `CrashPoint.AfterSave` crash on the operation before each decision. The replay must reach the same outcome. The [determinism rules](determinism.md#test-the-replay) explain what such a test can find.
- Every retry policy that retries only some exceptions.
- The path of each old version that parked runs still have.
