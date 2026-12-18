# Varig.Testing

Tests [Varig](https://www.nuget.org/packages/Varig) workflows in memory. `WorkflowTestHost` has an in-memory store, a clock that moves only when the test moves it, and crash simulation between steps. Nothing runs in the background, so a test can assert at once.

```shell
dotnet add package Varig.Testing --prerelease
```

## Create a host

Register the workflows and the fakes they use:

```csharp
await using var host = WorkflowTestHost.Create(
    varig => varig.AddWorkflow<SubscriptionOnboarding>(),
    services => services
        .AddSingleton<IProvisioning, FakeProvisioning>()
        .AddSingleton<IPayments, FakePayments>());
```

## Start a run, move time, publish events

Every host method that changes something executes the due runs until no run is due:

```csharp
await host.StartAsync<SubscriptionOnboarding>("onboarding-42", input);
await host.PublishEventAsync(serviceId, new ProvisionConfirmed(serviceId));
await host.AdvanceTimeAsync(TimeSpan.FromDays(14));

var result = await host.GetResultAsync<OnboardingResult>("onboarding-42");
```

- `AdvanceTimeAsync` moves the clock and executes the runs whose timers, wait timeouts or retry delays came due.
- `GetRunAsync` gives a run's status and error, for example to test a step that fails on its last attempt.
- `CancelAsync` cancels a run and executes the runs it woke, so the canceled run runs its undo actions at once.
- `SentMessages` lists the messages that runs sent with `SendAsync`. `ReceiveEventAsync` receives an event as the consumer of a broker does.

## Simulate a crash

`SimulateCrash` makes the next save of an operation's journal entry crash, as if the instance died. The run then resumes from its journal:

```csharp
host.SimulateCrash("charge", CrashPoint.BeforeSave);
await host.StartAsync<SubscriptionOnboarding>("onboarding-42", input);
```

With `CrashPoint.BeforeSave`, the journal has no result, so the step runs again: the test proves that the step is safe to run twice. With `CrashPoint.AfterSave`, the journal has the result, so the step does not run again.

## Learn more

- [Testing](https://vulthil.github.io/Varig/main/articles/testing.html): retries, failures, events and crash simulation.
- [Documentation](https://vulthil.github.io/Varig/) and [source code](https://github.com/Vulthil/Varig)
