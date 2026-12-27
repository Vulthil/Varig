# Varig – Project Brief

Dec 5, 2026 · Alexander

## Vision

Varig is an open-source .NET library for durable execution: Temporal-style workflows that need only a NuGet package and the team's existing EF Core database. The name is Danish for "lasting" or "durable" (check NuGet, GitHub and domain availability before committing).

**Pitch:** write a multi-step business process as one plain C# method. If the process crashes, restarts or is redeployed mid-way, it resumes exactly where it stopped. No extra cluster, sidecar or cloud lock-in.

**Target users:** .NET backend teams with EF Core and Postgres or SQL Server who run payments, onboarding, provisioning, order flows or AI agent runs, and today hand-roll status columns, retry tables and saga state machines.

**Business model (later):** MIT-licensed core. Paid add-ons such as a workflow dashboard, multi-node coordination and support.

## Core concepts

A workflow is a method whose steps are journaled to the database, so it can be replayed to its last completed step after any failure.

- **Workflow:** a C# method marked as a workflow. It orchestrates steps and must be deterministic.
- **Step:** a unit of side-effecting work (DB write, HTTP call, payment). Its result is saved when it completes. On replay, completed steps return their saved result instead of running again.
- **Replay:** after a crash, another instance re-runs the workflow method from the top. Completed steps are skipped, and execution continues at the first unfinished step.
- **Durable timer:** `Sleep(TimeSpan)` parks the workflow in the database. Nothing is held in memory, so waits of days are fine.
- **Wait for event:** `WaitForEventAsync<T>(name, correlationKey, timeout)` parks the workflow until a message of that type with that correlation key arrives, then wakes it on whichever instance receives it. A correlation key, not a predicate, so the database can do the match.
- **Retries and compensation:** per-step retry policies, plus undo actions when a later step fails.
- **Determinism rule:** code outside steps must produce the same decisions on every replay. No `DateTime.Now`, `Guid.NewGuid()`, randomness or direct I/O outside a step; the engine provides deterministic replacements.

This is the outbox pattern taken further: the outbox guarantees one message eventually gets sent, durable execution guarantees a whole sequence eventually completes.

## Positioning

Varig's gap is durable workflows as plain code with zero new infrastructure. Competitor details are approximate and should be re-checked before launch.

| Option | Model | Extra infrastructure | Varig's angle |
| --- | --- | --- | --- |
| Temporal | Code-first workflows | Separate Temporal cluster | Same model, no cluster |
| Azure Durable Functions / Durable Task | Code-first orchestrations | Azure or Durable Task backend | Runs anywhere EF Core runs |
| Dapr Workflows | Code-first workflows | Dapr sidecar and runtime | No sidecar |
| MassTransit sagas | State machines | Message broker; v9 is commercial | Sequential code, MIT |
| Wolverine sagas | Message-handler sagas | Wolverine messaging stack | Works with any or no bus |
| DBOS | Code-first, Postgres-backed | None | Proves the model; .NET support unclear |

Varig is an alternative to a saga library, not a drop-in replacement: migrating means rewriting each state machine as a method (`docs/articles/sagas.md` shows one). A migration guide or adapter can come later.

## Microservice fit

Varig implements orchestration: the service that owns a business process runs the workflow, and every other service stays unchanged.

```mermaid
flowchart LR
    subgraph Sub["Subscription service"]
        WF["Varig workflow<br/>steps journaled; parks while waiting"]
        DB[("Service database<br/>state, journal, outbox")]
        WF --- DB
    end
    Broker["Message broker<br/>RabbitMQ or ASB"]
    Prov["Provisioning<br/>downstream service, own DB, no Varig"]
    DB -- "outbox sends" --> Broker
    Broker -- "command" --> Prov
    Prov -- "result event" --> Broker
    Broker -- "wakes workflow" --> WF
```

The workflow writes a command to its outbox in the same transaction as the step, the broker delivers it, and the downstream service later publishes a result event that wakes the parked workflow on any instance.

- **Database per service holds:** workflow state lives only in the owning service's database.
- **Downstream services need nothing new:** they consume commands and publish events as usual, or expose HTTP.
- **Idempotency:** commands can arrive twice after a crash, so each carries a stable message id (workflow id + step name) for deduplication.
- **Not for choreography:** flows where services just react to each other's events need no central coordinator. Use Varig for processes like payments, onboarding and provisioning.

## Repo layout and packages

One repo, a dependency-free core, and thin provider and transport packages around it.

```
Varig/
├── src/
│   ├── Varig                      // core engine
│   ├── Varig.EntityFrameworkCore  // EF Core store
│   ├── Varig.Npgsql               // Postgres tuning
│   ├── Varig.SqlServer            // SQL Server tuning
│   ├── Varig.RabbitMq             // transport
│   ├── Varig.AzureServiceBus      // transport
│   ├── Varig.Testing              // test harness
│   └── Varig.Analyzers            // Roslyn analyzers
├── samples/
│   └── SubscriptionOnboarding     // flagship example
├── tests/
├── benchmarks/
└── docs/
```

| Package | Responsibility | Dependencies |
| --- | --- | --- |
| Varig | Runtime, step journal, replay, timers, WaitForEvent, retries, compensation, storage and transport abstractions | None beyond Microsoft.Extensions.* |
| Varig.EntityFrameworkCore | Workflow state and outbox in the user's own DbContext, same transaction as their data | EF Core |
| Varig.Npgsql | `FOR UPDATE SKIP LOCKED` work pickup, `LISTEN/NOTIFY` wake-ups instead of polling | Npgsql EF provider |
| Varig.SqlServer | `READPAST`/`UPDLOCK` work pickup | SQL Server EF provider |
| Varig.RabbitMq, Varig.AzureServiceBus | Send commands via the outbox, correlate incoming events to waiting workflows | Broker client |
| Varig.Testing | In-memory runtime, controllable time, crash simulation between steps | Varig |
| Varig.Analyzers | Compile-time determinism warnings (DateTime.Now, Guid.NewGuid, randomness, I/O outside steps) | Roslyn |

Kept out of this repo: `Varig.Dashboard` (future paid add-on) and the kernel integration, `Vulthil.Varig` and `Vulthil.Varig.Messaging` (they live in the kernel repo).

## v1 scope

v1 ships a single-database, Postgres-first engine that is correct under crashes and easy to test; everything else waits.

**In v1**

- [x] Core engine: workflow registration, start, replay, step journal
- [x] `Step`, `Sleep`, `WaitForEvent` (signal API, no broker yet)
- [x] Per-step retry policies with backoff
- [x] EF Core store and Postgres provider
- [x] Multiple app instances safely sharing work (row locking + leases)
- [x] Varig.Testing: in-memory runtime, fake clock, crash-between-steps simulation
- [x] One analyzer rule: `DateTime.Now`/`UtcNow` inside a workflow *(since joined by VARIG002 new ids, VARIG003 randomness and VARIG004 I/O)*
- [x] SubscriptionOnboarding sample
- [x] Docs: getting started, determinism rules, testing
- [x] Transactional start: a run created in the same `SaveChanges` as the application's data (`IDbContextWorkflowStarter`)
- [x] SQL Server provider (`Varig.SqlServer`): `UPDLOCK`/`READPAST` pickup and deadlock retries; the worker polls, because SQL Server has no notifications
- [x] Workflow versioning: `[WorkflowVersion]` on the class, a version per run, and `context.WorkflowVersion` to keep the path of parked runs
- [x] Compensation: a `Compensation` keeps an undo action per completed step and runs them newest first, when the workflow asks or when a run fails (`docs/articles/compensation.md`)
- [x] Child workflows: `RunChildAsync`, and `StartChildAsync` to run children at the same time; a child is a run of its own (`docs/articles/child-workflows.md`)
- [x] Messaging core: `SendAsync` saves a message in an outbox in the transaction of its journal entry, a relay sends it through an `IMessageTransport`, and `ReceiveEventAsync` wakes runs with broker events (`docs/articles/messaging.md`)
- [x] Cancellation: `IWorkflowClient.CancelAsync` saves a cancel request; the run takes it at its next durable operation as `WorkflowCanceledException`, runs its undo actions and ends as `Canceled`, and the cancel reaches its unfinished children (`docs/articles/cancellation.md`)
- [x] Retention: the worker deletes finished runs, their journals and old events after `FinishedRunRetention` (30 days by default), and `IWorkflowClient.DeleteRunAsync` deletes one finished run with its children (`docs/articles/retention.md`)
- [x] Monitoring: traces and metrics through `ActivitySource` and `Meter` under the names in `VarigTelemetry`, with no OpenTelemetry package; a run stores the trace context of its start, so its executions show in that trace; outbox messages and events store theirs too, so a message carries the run's trace to the service that receives it, and the run that takes an event links to the code that published it (`docs/articles/monitoring.md`)
- [x] RabbitMQ transport (`Varig.RabbitMq`): publisher-confirmed sends with the mandatory flag, one quorum queue per application bound to an exchange per event, and an error queue for messages that are not events (`docs/articles/rabbitmq.md`)

**Deferred**

- Azure Service Bus transport package and the MassTransit bridge. *`Varig.RabbitMq` is done.*
- Dashboard

## Draft API sketch

The API below was the starting point. The decided API is in `src/Varig`, with usage in `docs/articles/concepts.md`.

**Defining a workflow**

```csharp
public sealed class SubscriptionOnboarding(IProvisioning provisioning, IPayments payments)
    : Workflow<OnboardingInput, OnboardingResult>
{
    public override async Task<OnboardingResult> RunAsync(
        OnboardingInput input, IWorkflowContext ctx)
    {
        var serviceId = await ctx.Step("provision",
            ct => provisioning.ProvisionAsync(input.CustomerId, ct),
            retry: RetryPolicy.Exponential(maxAttempts: 5));

        await ctx.Step("charge", ct => payments.ChargeAsync(input.OrderId, ct));

        var confirmed = await ctx.WaitForEvent<ProvisionConfirmed>(
            e => e.ServiceId == serviceId, timeout: TimeSpan.FromHours(2));

        if (confirmed is null)
            return OnboardingResult.TimedOut;

        await ctx.Sleep(TimeSpan.FromDays(14));
        await ctx.Step("trial-ending-email", ct => SendTrialEndingAsync(input, ct));

        return OnboardingResult.Completed;
    }
}
```

**Registration**

```csharp
builder.Services.AddVarig(varig =>
{
    varig.AddWorkflow<SubscriptionOnboarding>();
    varig.UseEntityFrameworkCore<AppDbContext>()
         .UseNpgsql();
});
```

**Starting and signalling**

```csharp
var handle = await workflows.StartAsync<SubscriptionOnboarding>(
    workflowId: $"onboarding-{order.Id}", input);   // idempotent on workflowId

await workflows.SignalAsync(new ProvisionConfirmed(serviceId));
```

**Design choices to settle**

- Named steps (`"provision"`) vs. position-based step identity. Named is more robust to code edits; position-based is less typing.
- Class-per-workflow (above) vs. attribute on any method.
- `ctx` passed explicitly vs. ambient static API. Explicit is easier to analyze and test.

## Technical design notes

Correctness under crashes and concurrency is the product; every design choice below serves it.

**Storage model (first draft)**

| Table | Purpose |
| --- | --- |
| `varig_workflows` | One row per run: id, type, input, status, lease owner, lease expiry, wake-up time |
| `varig_steps` | Journal: workflow id, step name, attempt, status, serialized result or error |
| `varig_waits` | Parked event waits: workflow id, event type, correlation key, timeout |
| `varig_outbox` | Messages to publish, written in the same transaction as the step |

**Hard problems**

1. **Exactly-once illusion.** A step can run, then crash before its result is saved. Steps are at-least-once; downstream calls need a stable idempotency key (workflow id + step name), which the engine must supply.
2. **Determinism.** Replay breaks if workflow code branches on time, randomness or external state. Enforce with analyzers plus deterministic `ctx.Now` and `ctx.NewGuid()`. *Done: Varig.Analyzers reports clock reads (VARIG001), new ids (VARIG002), random numbers (VARIG003) and I/O (VARIG004) outside a step.*
3. **Concurrency across instances.** Two nodes must never run the same workflow at once. Use leases with expiry plus `SKIP LOCKED` pickup; handle lease loss mid-step.
4. **Versioning.** Changing workflow code while runs are parked can break replay. Defer for v1, but keep step names in the journal so a later version check is possible. *Done: each run keeps the workflow version it was created with (`[WorkflowVersion]`, 1 by default) in the runs table, and code branches on `context.WorkflowVersion`. An instance parks a run whose version it does not support, for a minute, instead of failing it.*
5. **Serialization.** Step results and inputs are persisted; pick System.Text.Json with explicit contracts and plan for schema evolution.
6. **Wake-up latency.** Polling is simple but slow; Postgres `LISTEN/NOTIFY` gives near-instant wake-ups with polling as fallback. *Done: Varig.Npgsql notifies in the transaction of each write that makes a run due at once, and the worker still polls for timers and lost notifications.*
7. **Replay cost.** Long workflows replay many steps. Keep replay cheap (journal lookups only) and consider snapshots later.

## Relationship to Vulthil.SharedKernel

Varig is a separate repo and brand with no dependency on Vulthil.SharedKernel; the kernel integrates with Varig, not the other way around.

- **Why separate:** positioning (no DDD buy-in required), a wider audience, independent licensing for open core, and an independent release cadence.
- **Outbox:** Varig owns its own outbox, tuned for workflows (waking parked runs). The kernel's outbox may later reuse Varig's.
- **Bridge packages:** the kernel repo's Varig family, on a preview line while Varig is. `Vulthil.Varig` starts a workflow with the unit of work's save, through the kernel's outbox, and lets domain events start or wake workflows. `Vulthil.Varig.Messaging` sends workflow messages through `Vulthil.Messaging` and gives the events of a queue to waiting workflows.
- **Reuse:** port proven ideas (outbox relay, Testcontainers test base) rather than referencing kernel packages.

## Open questions

- [ ] Is the name Varig free on NuGet, GitHub and as a domain? *NuGet: free (Dec 5, 2026). GitHub and domain: not checked.*
- [x] Target frameworks: .NET 10 only, or .NET 9 and 10? *Decided: net10.0 and net11.0, like Vulthil.SharedKernel.*
- [x] Named vs. position-based step identity. *Decided: named; the name is a string or an enum value.*
- [x] Class-per-workflow vs. attribute-on-method API. *Decided: class per workflow.*
- [x] `ctx` passed explicitly vs. ambient static API. *Decided: explicit, named `context` in full.*
- [x] How a wait matches an event. *Decided: event type + correlation key, not a predicate. An event published after the run started and not yet used by it matches.*
- [x] Package versioning. *Decided: one version for all packages, tagged vX.Y.Z.*
- [ ] Does DBOS or another project already offer a .NET SDK on Postgres?
- [ ] License: MIT core confirmed; which features are reserved for paid add-ons?

## First Claude Code session

**Status:** all 8 steps are done, and every item in [v1 scope](#v1-scope) is ticked. Some [open questions](#open-questions) are still open.

This brief lives at `docs/brief.md`. Work through these in order:

1. Create the solution skeleton matching the repo layout, with `Directory.Build.props`, central package management, nullable and warnings-as-errors.
2. Settle the open API questions above, then write the core abstractions in `Varig`: `Workflow<TIn,TOut>`, `IWorkflowContext`, `IWorkflowStore`, `RetryPolicy`.
3. Build the in-memory runtime in `Varig.Testing` first, with fake clock and crash simulation, so engine behavior is testable before any database work.
4. Write replay tests: crash after each step, confirm completed steps never re-run and the workflow finishes.
5. Add `Varig.EntityFrameworkCore` + `Varig.Npgsql` with Testcontainers integration tests for leases and concurrent pickup, plus the hosted worker that calls `WorkflowEngine` in a loop and renews the lease of a long step.
6. Add the `DateTime.Now` analyzer rule.
7. Build the SubscriptionOnboarding sample and a README quick start.
8. Generate a `CLAUDE.md` capturing conventions decided along the way.
