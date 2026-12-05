---
paths:
  - "tests/**"
  - "samples/**/*.Tests/**"
---

# Tests

- Use xUnit v3 and Shouldly. Do not reference Vulthil.xUnit or any other Vulthil.* package: Varig has no dependency on Vulthil.SharedKernel.
- Name a test project `tests/<Assembly>.Tests/<Assembly>.Tests.csproj` and import `Varig.TestRunner.props` from it; the root `Directory.Build.props` grants that name `InternalsVisibleTo`.
- Follow the Arrange-Act-Assert pattern for better readability and maintainability.
- Do not add comments inside test methods except Arrange, Act and Assert; rename the test method to be descriptive of the behavior being tested instead of adding comments.
- Use `TestContext.Current.CancellationToken` for cancellation tokens in tests.
- Control time with `FakeTimeProvider` (Microsoft.Extensions.Time.Testing). Never wait on real time in a test.
- Prefer hand-written fakes and the `Varig.Testing` in-memory runtime over mocks: replay and crash behavior is easier to read and to trust against a real (in-memory) implementation.
- Do not use `Host.CreateApplicationBuilder()` for a test builder that never becomes a host the test disposes (for example one that only feeds `BuildServiceProvider()` or a configurator); use `Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings())` instead. The default builder watches `appsettings.json` for changes, and Linux CI allows only 128 file watchers (inotify instances) per user across all test processes that run at the same time.
