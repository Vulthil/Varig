# CLAUDE.md

Varig is a durable execution library for .NET. The vision, scope, and the open design questions are in `docs/brief.md`; read it before design work.

## Design decisions
- A workflow is a class: `Workflow<TIn, TOut>` with `RunAsync(TIn input, IWorkflowContext ctx)`. Workflow code reaches the engine only through the `ctx` it receives.
- A step's identity is a stable name the user writes: a string or an enum value. The journal keys results by workflow id + step name, and the same pair is the idempotency key the engine gives to downstream calls. Position never identifies a step, so adding or moving a step leaves parked runs replayable.
- Workflow code outside a step is deterministic: it reads time and new ids from `ctx` (`ctx.Now`, `ctx.NewGuid()`) and does I/O only inside a step.
- `Varig` (the core) depends on Microsoft.Extensions.* abstractions only. Provider and transport packages depend on the core, never the reverse.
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
- Add the project of a deferred package (`docs/brief.md`: SQL Server, the transports) when its code starts: every packable project under `src/` ships with the next release, empty or not.

## Code
- Comments inside method bodies must explain *why*, not *what*: a why-comment states a constraint, invariant, or rationale the code cannot express on its own (e.g. concurrency/ordering requirements, the reason for a workaround, a justification for otherwise-surprising deliberate behavior). Narration/what-comments — restating what the next line does, section-header comments, play-by-play commentary — are not allowed. For complex logic, prefer extracting it into a separate method with a descriptive name over adding a comment.
- Library code under `src/` must call `ConfigureAwait(false)` on every `await` (including the implicit awaits in `await using`/`await foreach`) — `CA2007` is enforced as an error for `src/` only. Tests and samples are exempt and should not add it.
- Run the tests with `./eng/coverage.ps1 -NoCoverage` (the same script CI runs).

The rules for C# style, documentation and the public API, and tests are in `.claude/rules/`; each one loads when you work on files that match its `paths`.
