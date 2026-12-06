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

## Start a run

```csharp
var run = await host.StartAsync<SubscriptionOnboarding>("onboarding-42", input);
```

`StartAsync` returns the run as it is after the executions. Its `Status` is `Completed`, `Failed` or `Parked`. For a completed run, `GetResultAsync` gives the typed result:

```csharp
var result = await host.GetResultAsync<OnboardingResult>("onboarding-42");
```

## Move time

A timer, a wait timeout or a retry delay parks the run. `AdvanceTimeAsync` moves the clock and executes the runs that became due:

```csharp
await host.AdvanceTimeAsync(TimeSpan.FromDays(14));
```

## Publish events

`PublishEventAsync` stores the event and executes the runs it woke:

```csharp
await host.PublishEventAsync("service-7", new ProvisionConfirmed());
```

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

## Look inside

`host.Store` is the `InMemoryWorkflowStore`. `GetJournalAsync` gives the journal of a run, one entry per operation name, with its status, attempt number and result.
