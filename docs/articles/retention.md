# Retention

A finished run stays in the database: its input, its journal, and its result or error. Varig deletes finished runs after a retention period, so the tables do not grow without end. `IWorkflowClient.DeleteRunAsync` deletes one run at once, for example to erase personal data.

## Finished runs are deleted after 30 days

`FinishedRunRetention` sets how long Varig keeps a run after it completes, fails or is canceled. The default is 30 days:

```csharp
services.AddVarig(varig =>
{
    varig.FinishedRunRetention = TimeSpan.FromDays(90);
});
```

- The worker deletes once an hour. It deletes the runs that finished before the retention period, with their journal entries, and the events that were published before it.
- It deletes in batches of 1,000 rows, so one delete never holds a long transaction. It deletes the oldest rows first.
- A failed delete logs a warning (event 20) and tries again an hour later. A delete that found rows logs how many (event 19).
- Every instance with a worker deletes. Two instances that delete at the same time do not disturb each other: a row that one deletes, the other skips.
- To keep finished runs forever, set `FinishedRunRetention = null`.

With `WorkerEnabled = false`, Varig deletes nothing by itself. To delete on your own schedule, call `WorkflowEngine.DeleteExpiredRunsAsync`. It deletes what the worker deletes, with the same `FinishedRunRetention`, and returns the number of runs it deleted:

```csharp
var deleted = await engine.DeleteExpiredRunsAsync(cancellationToken);
```

## What the retention keeps

- **A finished child of an unfinished parent.** The parent reads the child's result from the child run, so the child stays until its parent finishes.
- **An event that an unfinished run can still take.** An event matches the runs that were created before it was published, so an event stays while a run that was created before it is unfinished.
- **The outbox.** A message has no link to its run, so the relay sends the messages of a deleted run.

`IWorkflowClient.ReceiveEventAsync` drops a redelivered broker message by its event id. After the retention deletes the event, a redelivery of it is a new event. A broker redelivers within minutes, so keep the retention longer than that.

## Delete one run

`DeleteRunAsync` deletes one finished run, its journal, and its child runs:

```csharp
var deleted = await client.DeleteRunAsync("onboarding-42");
```

It returns `true` when it deleted the run, and `false` when no run has the id. Use it to erase personal data, for example under the GDPR: the input, the journal and the result of a run can hold that data.

- **An unfinished run cannot be deleted.** `DeleteRunAsync` throws `InvalidOperationException` and deletes nothing. [Cancel](cancellation.md) the run first, and delete it after it ends as `Canceled`.
- **A run with an unfinished child, or with an unfinished parent, cannot be deleted** for the same reason. A parent still reads the result of its child.
- **The events stay.** An event belongs to its correlation key, not to one run. The retention deletes it later.
- **The messages that the run sent still go out**, as for the retention.

After the delete, the id is free. `StartAsync` with the same id starts a new run. The same is true after the retention deletes a run. So `StartAsync` returns the existing run for a repeated id only while the run is stored: keep the retention longer than the time in which your application can start the same run again.

## Test a delete

`WorkflowTestHost` does not run the retention. Its `Client` deletes one run. A run that waits must end first:

```csharp
await host.StartAsync<SubscriptionOnboarding>("onboarding-42", input);
await host.CancelAsync("onboarding-42", "The customer asked to erase their data.");

var deleted = await host.Client.DeleteRunAsync("onboarding-42");
Assert.True(deleted);
```
