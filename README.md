# Varig

Durable execution for .NET. Write a multi-step business process as one plain C# method. If the process crashes, restarts or is redeployed mid-way, it resumes exactly where it stopped. No extra cluster, sidecar or cloud lock-in: Varig needs only a NuGet package and your existing EF Core database.

> **Status:** early development. There is no usable release yet.

*Varig* is Danish for "lasting" or "durable".

## Packages

| Package | Responsibility |
| --- | --- |
| `Varig` | Runtime, step journal, replay, durable timers, wait for event, retries |
| `Varig.EntityFrameworkCore` | Workflow state and outbox in your own DbContext, in the same transaction as your data |
| `Varig.Npgsql` | PostgreSQL work pickup (`FOR UPDATE SKIP LOCKED`) and `LISTEN/NOTIFY` wake-ups |
| `Varig.Testing` | In-memory runtime, controllable clock, crash simulation between steps |
| `Varig.Analyzers` | Compile-time warnings for code that breaks workflow determinism |

## Building

Requires the .NET SDK in [`global.json`](global.json) and the .NET 10 runtime.

```bash
dotnet tool restore
dotnet build -c Release
pwsh ./eng/coverage.ps1 -NoBuild -NoCoverage
```

The PostgreSQL tests start a database in a container, so they need Docker.

## Contributing

See [CONTRIBUTING.md](.github/CONTRIBUTING.md).

## License

[MIT](LICENSE)
