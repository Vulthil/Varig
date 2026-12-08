# Determinism rules

Varig runs a workflow's code again after every park, crash and redeploy. This page explains why that code must make the same decisions every time, what it may and may not do outside a step, and how to change a workflow while runs are parked.

## Why the code must be deterministic

A run does not stay in memory while it waits. When it continues, another instance calls `RunAsync` again from the top. This is a *replay*. Each durable operation that the journal already holds returns its saved result at once, and the code continues to the first operation that has no result yet.

The code between the durable operations runs again on every replay. If it makes another decision than the first execution did, the replay takes another path. Take a workflow that decides with the clock whether an invoice is overdue:

```csharp
if (DateTimeOffset.UtcNow > input.DueAt)
{
    return InvoiceOutcome.Unpaid;
}
```

The first execution is before the due date, so it waits for the payment. When the payment arrives after the due date, the replay reads the clock again, finds the invoice overdue, and ends the run as `Unpaid`. The workflow is *deterministic* when the same journal always gives the same path. Here, `context.Now` makes it deterministic: it returns the time that the journal saved for that point of the run.

Varig does not notice when a replay takes another path. The run continues on the new path: the operations that it completed on the old path stay in the journal, but the workflow does not read them again.

## What code outside a step must not do

Code inside a step runs once per attempt, and the journal keeps its result. Code outside a step runs on every replay, so it must give the same result every time:

| Outside a step, do not | Instead |
| --- | --- |
| Read the clock: `DateTime.Now`, `DateTimeOffset.UtcNow`, `TimeProvider.GetUtcNow()` | Read `context.Now`. |
| Make a new id: `Guid.NewGuid()`, `Guid.CreateVersion7()` | Call `context.NewGuid("name")`. The same run and name always give the same id. |
| Make a random number: `Random.Shared`, `RandomNumberGenerator` | Make it in a step. |
| Call a database, an HTTP API, a message queue or the file system | Call it in a step. |
| Read configuration or options that can change between deploys | Put the value in the input when you start the run, or read it in a step. |
| Read the machine: `Environment.MachineName`, environment variables, the local time zone or the current culture | Read it in a step, or use a fixed value, such as `CultureInfo.InvariantCulture`. |
| Use `string.GetHashCode()`, which is different in each process | Use a fixed hash, such as SHA-256. |
| Wait with `Task.Delay` | Call `context.SleepAsync`. A sleep parks the run, and a replay does not wait again. |
| Keep state in static fields that runs share | Keep it in local variables, or return it from a step. |
| Start a durable operation while another one runs, for example with `Task.WhenAll` | Await each operation before you start the next. Two at the same time fail the run. |

A random number in a step is saved in the journal, so every replay gets the same number:

```csharp
var variant = await context.StepAsync("pick-variant", _ => Task.FromResult(Random.Shared.Next(2)));
```

A value from configuration goes in the input. The [SubscriptionOnboarding sample](https://github.com/Vulthil/Varig/tree/main/samples/SubscriptionOnboarding) reads the trial length when it starts a run, so a replay uses the trial length that the run started with, also after a deploy that changes the setting:

```csharp
var input = new OnboardingInput(request.OrderId, request.CustomerId, request.Plan, options.Value.TrialPeriod);
await client.StartAsync<SubscriptionOnboarding>($"onboarding-{request.OrderId}", input);
```

The [`Varig.Analyzers`](analyzers.md) package checks the first four rows of the table: clock reads (VARIG001), new ids (VARIG002), random numbers (VARIG003), and I/O through `HttpClient`, files, databases, sockets and processes (VARIG004). The other rows have no analyzer yet.

## What code outside a step may do

- Compute with the input and with the results of durable operations: branches, loops, LINQ and string formatting.
- Read `context.Now`, `context.NewGuid(name)` and `context.WorkflowId`.
- Catch `StepFailedException`, for example to undo the steps that already ran. A catch-all cannot stop a park: Varig parks a run without an exception.
- Log. A log line outside a step is written again on every replay. Log inside a step to write it once for each attempt.

Each durable operation in a loop needs its own name. Put the loop counter in the name:

```csharp
for (var number = 1; number <= 3; number++)
{
    var paid = await context.WaitForEventAsync<InvoicePaid>(
        $"payment-{number}", correlationKey: input.InvoiceId, timeout: TimeSpan.FromDays(7));
    if (paid is not null)
    {
        return InvoiceOutcome.Paid;
    }

    await context.StepAsync(
        $"reminder-{number}",
        step => mailer.SendReminderAsync(input.InvoiceId, number, step.IdempotencyKey, step.CancellationToken));
}

return InvoiceOutcome.Unpaid;
```

## A step's result must survive JSON

The first execution gets the value that the step returned. A replay gets the value that it reads back from the journal, which keeps it as JSON. When the JSON loses data, the replay sees another value than the first execution did.

- Return plain data: records, strings, numbers and collections of them.
- Give every property a public setter, or a constructor parameter with the same name, so that `System.Text.Json` can set it.
- Do not return objects that hold a connection, a stream or a handle.

Varig serializes with `JsonSerializerDefaults.Web`. To change the options, use `VarigBuilder.JsonSerializerOptions`.

## Change a workflow while runs are parked

A deploy can change a workflow's code while runs of it are parked. Each parked run then replays its journal with the new code. Durable operations are found by name, not by position, so many changes are safe:

| Change | What a parked run does |
| --- | --- |
| Add a durable operation | Runs it when the replay reaches it. |
| Move a durable operation | Finds its result by name. |
| Remove a durable operation | Ignores its result. |
| Change the code inside a step | Uses the new code the next time the step runs. A completed step keeps its result. |
| Change a timer's duration or a wait's timeout | Keeps the wake time that it saved. The new duration applies to runs that reach the operation later. |
| Rename the workflow class or an event type | Finds them by the old name only. Register the old name: `AddWorkflow<SubscriptionSignup>("SubscriptionOnboarding")`. |

These changes need care:

- **Rename a durable operation.** The journal has no result under the new name, so the operation runs again. A step also gets a new idempotency key, so the downstream service cannot recognize the second call. Keep the old name.
- **Use a name for another kind of operation.** When the journal has a step under a name that the code now uses for a timer or a wait, the run fails. Give the new operation a new name.
- **Change a step's result type or the input type.** A parked run reads the stored JSON as the new type. Add properties, but do not rename or remove them. Store an enum by its name, with `JsonStringEnumConverter`, so that a new member in any position keeps stored values readable.
- **Change a decision.** A parked run replays with the new condition, and can take another path than before. The operations of the old path stay in the journal, unread.

When a change is not safe for parked runs, give the workflow a new version.

### Keep the old path with a workflow version

Each run keeps the version of its workflow that it started on, for its whole life. `context.WorkflowVersion` returns it, so the code can keep the old path for old runs and take the new path for new runs:

```csharp
[WorkflowVersion(2)]
public sealed class SubscriptionOnboarding(IFraudCheck fraudCheck, IPayments payments)
    : Workflow<OnboardingInput, OnboardingResult>
{
    public override async Task<OnboardingResult> RunAsync(OnboardingInput input, IWorkflowContext context)
    {
        if (context.WorkflowVersion >= 2)
        {
            await context.StepAsync(
                "fraud-check",
                step => fraudCheck.CheckAsync(input.CustomerId, step.IdempotencyKey, step.CancellationToken));
        }

        await context.StepAsync(
            "charge",
            step => payments.ChargeAsync(input.OrderId, step.IdempotencyKey, step.CancellationToken));

        // ...
    }
}
```

- A workflow without `[WorkflowVersion]` is version 1. So is every run that was stored before the workflow got the attribute.
- A new run starts on the version that the class has when the run is created. A run of version 1 never runs `fraud-check`, also after a deploy that adds it.
- Raise the version for each change that parked runs must not see. Keep the branch of an old version while runs of that version are pending or parked.
- The version is the same on every replay, so a branch on it is deterministic.

To test the path of an old version, start a run on it with `WorkflowTestHost.StartOnVersionAsync`: see [Test an old version](testing.md#test-an-old-version).

### Remove an old version

When no run of an old version is pending or parked, remove the branch of that version and raise `MinimumVersion` to the oldest version that the code still has:

```csharp
[WorkflowVersion(3, MinimumVersion = 2)]
```

The store keeps each run's version in the `WorkflowVersion` column of `varig_workflow_runs`. This query finds the runs that still need version 1:

```sql
SELECT "Id" FROM varig_workflow_runs
WHERE "WorkflowName" = 'SubscriptionOnboarding' AND "WorkflowVersion" < 2 AND "Status" IN ('Pending', 'Parked');
```

### A run that the instance cannot replay

An instance executes only the runs with a version from `MinimumVersion` to the version of its workflow class. It never fails another run. It parks the run for one minute and logs why, so an instance that supports the version can take it over:

| The run's version is | What happened | Log | What to do |
| --- | --- | --- | --- |
| Newer than the class's version | A rolling deploy: an instance with the old code leased a run that an instance with the new code started. | Warning, event ID 10 | Nothing. An instance with the new code takes the run within a minute. |
| Lower than `MinimumVersion` | The code no longer has the path of the run's version. | Error, event ID 11 | Deploy code that has that path again, with a lower `MinimumVersion`. |

### Or add another workflow class

For a change so large that one class with both paths is hard to read, keep the old class and add the new code as another workflow. The old class finishes the parked runs, and new runs start on the new class:

```csharp
services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .AddWorkflow<SubscriptionOnboardingVersion2>()
    .UseNpgsql<AppDbContext>());
```

Remove the old class when it has no pending or parked runs.

## Test the replay

`Varig.Testing` can crash a run after a step saved its result (`CrashPoint.AfterSave`). The run then replays from its journal at once. A test that checks the outcome and the calls to the fakes after the crash can find code that gives another value on each call, such as a random number or `Guid.NewGuid()`. See [Simulate a crash](testing.md#simulate-a-crash).

Such a test cannot find code that gives another value only later, such as a clock read or a setting that a deploy changes, because the replay runs at once and in the same process. Follow the rules on this page for those.
