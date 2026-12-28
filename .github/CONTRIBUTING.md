# Contributing to Varig

First off, thank you for taking the time to contribute! Contributions of all kinds — bug
reports, feature ideas, documentation improvements, and code — are genuinely appreciated.

This document explains how to get set up, the conventions we follow, and how to submit
your changes for review.

## Ways to Contribute

- **Report a bug** — open a [bug report](https://github.com/Vulthil/Varig/issues/new?template=bug_report.yml).
- **Request a feature** — open a [feature request](https://github.com/Vulthil/Varig/issues/new?template=feature_request.yml).
- **Improve the docs** — fixes and clarifications to the README, `docs/` articles, or XML
  documentation are always welcome.
- **Submit code** — pick up an open issue or propose a change via a pull request.

If you plan to work on a non-trivial change, please open an issue first so we can discuss
the approach before you invest significant effort.

## Prerequisites

- [.NET SDK 11.0.100](https://dotnet.microsoft.com/download) or later, and the .NET 10 runtime for the `net10.0` test runs (see [`global.json`](../global.json)).
- Docker, for the PostgreSQL, SQL Server and RabbitMQ tests (Testcontainers).

## Getting Started

```bash
# 1. Fork and clone the repository
git clone https://github.com/<your-username>/Varig.git
cd Varig

# 2. Restore local tools and build the solution
dotnet tool restore
dotnet build Varig.slnx -c Release

# 3. Run the test suite
pwsh ./eng/coverage.ps1 -NoBuild -NoCoverage
```

CI runs the tests in three groups, each in its own job. To run one group alone, add `-Group Containers` (PostgreSQL and RabbitMQ), `-Group SqlServer` or `-Group Other`. Only `Other` runs without Docker.

## Development Workflow

1. Create a topic branch off `main` (e.g. `feat/step-retries`, `fix/lease-renewal`).
2. Make your change in small, focused commits.
3. Ensure the build is clean and all tests pass locally.
4. Push your branch and open a pull request against `main`.

### Commit Messages

This repository follows the [Conventional Commits](https://www.conventionalcommits.org/)
specification — the release notes are generated from commit history. Use a single-line
message in the form `<type>(<scope>): <description>`, for example:

```
feat(core): add exponential backoff to step retries
fix(npgsql): renew the lease before it expires mid-step
docs(readme): clarify the determinism rules
```

Recognized types: `feat`, `fix`, `docs`, `perf`, `refactor`, `test`, `build`, `ci`, `style`, `chore`.

### Versioning

Every package shares one version and ships in every release, tagged `vX.Y.Z`.
[Nerdbank.GitVersioning](https://github.com/dotnet/Nerdbank.GitVersioning) computes the patch
number from the commits that touch `src/` or the shared build files, so a pull request never
edits a version. A maintainer bumps the major or minor version with the **Manual Version Bump**
workflow. A package version goes into `src/Packages.props` when a src project uses it, and into
`eng/Packages.props` when only tests, samples, or build tools use it.

## Coding Guidelines

The full conventions live in [`CLAUDE.md`](../CLAUDE.md) and the path-scoped rules in
[`.claude/rules/`](../.claude/rules). The essentials:

- Use **file-scoped namespaces** that match the directory structure.
- Prefer **immutable types** and use `record` for immutable data.
- Comments inside methods explain **why**, never **what**. For complex logic, extract a
  well-named method instead.
- Library code under `src/` calls `ConfigureAwait(false)` on every `await`.
- When you change a **public member**, update its **XML documentation**, the relevant docs
  in the [`docs/`](../docs) folder, and the README if applicable.
- Do not suppress **CS1591** — add the missing XML comments instead.
- Update the **Public API** files (`PublicAPI.*.txt`) for the affected assembly when public
  surface changes.

## Testing Guidelines

- Use **xUnit v3** and **Shouldly**, and follow the **Arrange–Act–Assert** pattern.
- Control time with `FakeTimeProvider`; never wait on real time in a test.
- Prefer hand-written fakes and the `Varig.Testing` in-memory runtime over mocks.
- Do not add comments inside test methods other than `Arrange`, `Act`, and `Assert`;
  name the test method to describe the behavior under test.

## Submitting a Pull Request

Before opening a PR, please confirm:

- [ ] The solution builds without warnings (`dotnet build -c Release`).
- [ ] All tests pass (`pwsh ./eng/coverage.ps1 -NoBuild -NoCoverage`).
- [ ] Public API, XML documentation, and docs are updated where applicable.
- [ ] Commits follow the Conventional Commits format.

Fill out the [pull request template](PULL_REQUEST_TEMPLATE.md) so reviewers have the
context they need. Continuous integration runs the build and full test suite on every PR;
all checks must pass before a change can be merged.

## License

By contributing, you agree that your contributions will be licensed under the
[MIT License](../LICENSE) that covers this project.
