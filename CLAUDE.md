# CLAUDE.md

Varig is a durable execution library for .NET. The vision, scope, and the open design questions are in `docs/brief.md`; read it before design work.

## Design decisions

### Workflow code
- A workflow is a class: `Workflow<TInput, TResult>` with `RunAsync(TInput input, IWorkflowContext context)`. Workflow code reaches the engine only through the `context` it receives.
- Every durable operation (step, timer, event wait) is identified by a stable name the user writes: a string or an enum member, unique within a run, with no `:`. The journal keys results by workflow id + name. Position never identifies an operation, so adding or moving one leaves parked runs replayable.
- Steps run at least once. A step receives a `StepContext` whose `IdempotencyKey` (`{WorkflowId}:{StepName}`) it passes to downstream calls.
- Workflow code outside a step is deterministic: it reads time from `context.Now` and new ids from `context.NewGuid(name)` (derived from workflow id + name, not call order), and does I/O only inside a step.
- An event wait matches on event type + correlation key, so the store matches it in the database. An event published after the run was created and not yet used by the run matches too, so an event that arrives before the wait is kept.
- A workflow runs one durable operation at a time; a second one that starts while another runs fails the run.
- A workflow's version comes from `[WorkflowVersion]`, 1 without it. A run keeps the version its workflow had when the run was created, for its whole life, and workflow code branches on `context.WorkflowVersion`. A version per run, not a named marker in code: the journal has no order, so a marker cannot tell whether a run passed it before the marker existed.
- Compensation needs no stored-format change. A `Compensation` keeps its undo actions in memory, so every replay adds them again, and each undo action runs as a plain step under the name the user writes. `Add` reserves that name in the run, so a clash fails when the workflow adds the undo action. `CompensateAsync` runs the undo actions newest first and removes them, and `Clear` removes them where the process is final. An exception that leaves `RunAsync` runs the rest before the run fails, so a C# `catch` is what marks a failure as handled. An undo action that fails for good does not stop the others: a `CompensationFailedException` lists the failures at the end.
- A child workflow is a run of its own, with the id `{ParentId}:{ChildName}` (`WorkflowContext.GetChildWorkflowId`, stored data like `NewGuid(name)`) and its parent in `ParentWorkflowId`. The parent creates the child before it journals the start, so a replay finds the child by its id and never starts a second one. The start reserves its name for the wait, as `Compensation.Add` does, so both share one journal entry. The wait is an event wait: the store publishes a `Varig.ChildFinished` event (correlation key: the child id) in the transaction that completes or fails a child, so a child that finishes first is kept. Event names that start with `Varig.` are reserved.
- An analyzer rule (`VARIGnnn`, listed in `docs/articles/analyzers.md`) checks a workflow class's `RunAsync`, constructors and initializers, and follows calls to the class's own members. A member that only steps or undo actions (`Compensation.Add`) reach is step code, so a rule never reports it. Every rule shares that scan (`WorkflowCodeScan`) and gives it only the API it reports (`IStepOnlyApi`). The I/O rule knows a list of types, not namespaces, so `Path` or `MemoryStream` never warns, and the randomness rule allows a `Random` with a seed.

### Engine and store
- A parked run replays against what an older Varig version stored, so stored data stays readable from one version to the next: the journal keys, the JSON of inputs, results and events, and the `NewGuid(name)` derivation, which `NewGuidNeverChangesBetweenVersionsOfVarig` pins.
- The store keeps a run's workflow and an event type by name: the class name, or the name passed to `AddWorkflow`/`AddEvent`.
- Instances of two versions share one store during a rolling deploy. An instance that does not know a run's workflow parks the run for a minute instead of failing it, because another instance may know it.
- The store keeps a run's workflow version in the runs table (`WorkflowVersion`, database default 1, so rows from a Varig without versions read as version 1). An instance executes only runs from the class's `MinimumVersion` to its `Version`. It parks any other run for a minute and logs why (event 10: newer, from a rolling deploy; event 11: below the minimum), and never fails it, because a later deploy can support the version again.
- A run stops (parks, or is interrupted by a store failure, a lost lease or shutdown) by awaiting a task that never completes, never by an exception, so a catch-all in workflow code cannot swallow it. A store failure never fails a run: the engine releases the lease and the run replays later.
- Varig keeps every time to the microsecond (`GetUtcNowInMicroseconds`), the precision PostgreSQL stores, so a replay reads the same `context.Now` from any store as the first execution saw.
- The EF Core store maps its tables in the application's DbContext (`modelBuilder.ApplyVarig()`), so the application's migrations create them. Every store call resolves its own DbContext in a new scope, so a store write never saves the application's pending changes.
- Transactional start is the one opt-in exception: `IDbContextWorkflowStarter.AddRun` adds a new run to a DbContext instance the application passes, and the application's own `SaveChanges` stores it, so the run commits with the application's data or not at all. A stored run with the same id fails that whole save (`DbUpdateException`), where `StartAsync` returns the existing run. Both build the run with the core's `IWorkflowRunFactory`, so they store the same run.
- A park and a publish run as serializable transactions, so they never miss each other; the store runs again a transaction the database rolled back (SQLSTATE class 40). A provider whose client reports no SQLSTATE registers an `ITransactionRollbackDetector` instead: Varig.SqlServer recognizes error 1205, a deadlock victim. A provider package adds row-locking pickup through `IRunPickupQuery`; without one, a conditional update still leases a run to one instance at a time. Varig.SqlServer's pickup takes `UPDLOCK` with `READPAST`, so it locks rows also when `READ_COMMITTED_SNAPSHOT` is on (the Azure SQL Database default).
- Every lease acquisition gets a new lease id, and the store rejects a write under an older one (`LeaseLostException`), so an instance that lost its lease never overwrites the new owner.
- While a run executes, the engine renews its lease every third of `LeaseDuration`. When the store says the lease is no longer current, or it expires before a renewal succeeds, the engine cancels the step's token and stops the run.
- `AddVarig` registers a hosted worker; `WorkerEnabled = false` turns it off. The worker leases only as many runs as it has free slots (`MaxConcurrentRuns`), so a leased run never waits for a slot while its lease runs out.
- The worker looks for due runs when the provider's `IDueRunSignal` fires, and every `PollingInterval` as the fallback that also finds timers that came due. Varig.Npgsql sends a `NOTIFY` in the transaction of each write that makes a run due at once (a new run, an event that wakes a run, a park that finds a stored event, a released lease), and each worker process listens on one connection of its own. SQL Server has no notifications, so Varig.SqlServer registers no signal and its worker only polls.
- `UseEntityFrameworkCore` adds a save interceptor to the application's DbContext (`ConfigureDbContext`). After a save that added a run through `IDbContextWorkflowStarter`, it sends the `NOTIFY` in the application's transaction, or just after the commit when there is none. After the commit a failed `NOTIFY` only logs, because the save has committed and polling finds the run.

### Dependencies
- `Varig` (the core) depends on Microsoft.Extensions.* abstractions only. Provider and transport packages depend on the core, never the reverse.
- Each target framework takes the EF Core major of its own runtime (EF Core 10 on net10.0, 11 on net11.0), and an EF Core provider package takes the provider major that matches. An application's EF Core provider must have Varig's EF Core major: an older provider fails at run time on a newer EF Core.
- Varig depends on no Vulthil.* package, tests included. Ideas from Vulthil.SharedKernel are ported, not referenced; the integration lives in the kernel repo as `Vulthil.SharedKernel.Varig`.

## Git
- Do not commit without explicit permission. Allow the developers a chance to review the code and give feedback before committing.
- Do not create commit descriptions. Only suggest the one-line commit message that describes the change.
- Write the commit message and the PR title in the Conventional Commits form `<type>(<scope>): <description>` (types in `.github/CONTRIBUTING.md`); the squash merge takes its subject from one of them, and the release notes group changes by that type.
- Do not add Co-Authored-By trailers.

## Versioning
- Every package under `src/` shares one version, from `src/version.json`, and every release ships all of them under one tag `vX.Y.Z`.
- Never edit a patch number: Nerdbank.GitVersioning computes it from the commits that touch `src/` or the shared build files (the `pathFilters` in `src/version.json`).
- Put a `PackageVersion` in `src/Packages.props` when a src project uses it, and in `eng/Packages.props` when only tests, samples, or build tools use it. The root `Directory.Packages.props` keeps the shared version properties and imports both. `eng/CheckPackageVersionFiles.targets` stops the build when a src project uses a version from `eng/Packages.props`.
- Change the major or minor version only through the **Manual Version Bump** workflow (`eng/bump_version.py`): minor for new backward-compatible API, major for a breaking change.
- Never create release tags by hand. The **Release** workflow tags each release.
- The package validation baseline is in `src/Directory.Build.props`; the release automation bumps it.
- Add the project of a deferred package (`docs/brief.md`: the transports) when its code starts: every packable project under `src/` ships with the next release, empty or not.

## Code
- Write every name in full words (`context`, `cancellationToken`, `exception`): abbreviations confuse readers.
- Comments inside method bodies must explain *why*, not *what*: a why-comment states a constraint, invariant, or rationale the code cannot express on its own (e.g. concurrency/ordering requirements, the reason for a workaround, a justification for otherwise-surprising deliberate behavior). Narration/what-comments — restating what the next line does, section-header comments, play-by-play commentary — are not allowed. For complex logic, prefer extracting it into a separate method with a descriptive name over adding a comment.
- Library code under `src/` must call `ConfigureAwait(false)` on every `await` (including the implicit awaits in `await using`/`await foreach`) — `CA2007` is enforced as an error for `src/` only. Tests and samples are exempt and should not add it.
- Run the tests with `./eng/coverage.ps1 -NoCoverage` (the same script CI runs).

The rules for C# style, documentation and the public API, tests, and samples are in `.claude/rules/`; each one loads when you work on files that match its `paths`.
