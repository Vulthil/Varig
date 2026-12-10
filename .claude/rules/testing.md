---
paths:
  - "tests/**"
  - "samples/**/*.Tests/**"
---

# Tests

- Use xUnit v3 and Shouldly.
- Name a library test project `tests/<Assembly>.Tests/<Assembly>.Tests.csproj` and import `Varig.TestRunner.props` from it; the root `Directory.Build.props` grants that name `InternalsVisibleTo`. A sample's test project is set up differently: see the samples rule.
- Name a test as a sentence that states the behavior, in PascalCase with no underscores: `AReleasedLeaseLetsAnotherInstanceTakeTheRunAtOnce`.
- Follow the Arrange-Act-Assert pattern for better readability and maintainability.
- Do not add comments inside test methods except Arrange, Act and Assert; rename the test method to be descriptive of the behavior being tested instead of adding comments.
- Use `TestContext.Current.CancellationToken` for cancellation tokens in tests.
- Control time with `FakeTimeProvider` (Microsoft.Extensions.Time.Testing). Never wait on real time in a test.
- Prefer hand-written fakes and the `Varig.Testing` in-memory runtime over mocks: replay and crash behavior is easier to read and to trust against a real (in-memory) implementation.
- Confirm that a new test can fail: break the code it covers on purpose, see the test fail, then restore the code.
- Every `IWorkflowStore` runs the shared contract tests: its test project links `tests/Shared/WorkflowStoreContractTests.cs` and derives a class that creates the store. A behavior that every store must have gets its test there.
- The PostgreSQL and the SQL Server tests each share one container (the `PostgresServer` and `SqlServerContainer` assembly fixtures), and each test gets its own database from `CreateDatabaseAsync`. They need Docker.
- A relational store behavior that does not depend on the database gets its test in an abstract class in `tests/Shared` (`RelationalStoreConcurrencyTests`, `RelationalEngineTests`), and each database's test project derives a class that creates the database and the store.
- `BackgroundService` starts `ExecuteAsync` on a background thread, so `StartAsync` returns before the worker does anything. A test of the worker or the lease renewal waits for a signal from the code under test (`ObservedStore` and `StepGate` in `tests/Varig.Tests/Runtime/Fixtures`, `ObservableTimeProvider` in `tests/Shared`), and moves the clock only after the code waits on it. `HangGuard` (`tests/Shared`) fails such a wait after 30 seconds, so a bug fails the test instead of blocking CI. A test project links the files of `tests/Shared` that it uses.
- Do not use `Host.CreateApplicationBuilder()` for a test builder that never becomes a host the test disposes (for example one that only feeds `BuildServiceProvider()` or a configurator); use `Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings())` instead. The default builder watches `appsettings.json` for changes, and Linux CI allows only 128 file watchers (inotify instances) per user across all test processes that run at the same time.
