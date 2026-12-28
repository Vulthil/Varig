---
paths:
  - "samples/**"
---

# Samples

- A sample is an application a user could copy. `samples/Directory.Build.props` does not import the root props, so a sample builds without the library analyzers, documentation, and packaging settings.
- A sample references the `src/` projects where an application would reference the packages. It references `Varig.Analyzers` as an analyzer: `OutputItemType="Analyzer" ReferenceOutputAssembly="false"`.
- A sample's tests go in `samples/<Sample>.Tests`. That project gets no `Varig.TestRunner.props`, so it sets `OutputType` to `Exe` and `UseMicrosoftTestingPlatformRunner`, and it references `xunit.v3`, `Shouldly`, and `Microsoft.Testing.Extensions.CodeCoverage` itself: `eng/coverage.ps1` runs every test project with `--coverage`.
- Add a sample and its tests to `Varig.slnx` under `/samples/`, so CI builds and tests them. Add the sample's assembly name to `-assemblyfilters` in `eng/coverage-report.ps1`, so the coverage report measures only the packages.
- When Varig's tables change, every sample with a DbContext needs a migration: `dotnet ef migrations add <Name> --project samples/<Sample>`. The sample's `TheMigrationsMatchTheModel` test fails until it has one.
