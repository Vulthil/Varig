<div align="center">

# Varig

<img src="Varig.png" alt="Varig" width="200" />

**Durable execution for .NET, in your own EF Core database.**

[![Build and Test](https://github.com/Vulthil/Varig/actions/workflows/ci.yml/badge.svg)](https://github.com/Vulthil/Varig/actions/workflows/ci.yml)
[![Release](https://github.com/Vulthil/Varig/actions/workflows/release.yml/badge.svg)](https://github.com/Vulthil/Varig/actions/workflows/release.yml)
[![Coverage](https://gist.githubusercontent.com/Vulthil/6f96c51170b5925c498d8c8dee1cf81a/raw/badge_combined.svg)](https://github.com/Vulthil/Varig/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/vpre/Varig?label=NuGet)](https://www.nuget.org/packages/Varig)

[Documentation](https://vulthil.github.io/Varig/) ·
[Getting started](docs/articles/getting-started.md) ·
[Report a Bug](https://github.com/Vulthil/Varig/issues/new?template=bug_report.yml) ·
[Request a Feature](https://github.com/Vulthil/Varig/issues/new?template=feature_request.yml)

</div>

---

Durable execution for .NET. Write a multi-step business process as one plain C# method. If the process crashes, restarts or is redeployed mid-way, it resumes exactly where it stopped. No extra cluster, sidecar or cloud lock-in: Varig needs only a NuGet package and your existing EF Core database.

> **Status:** stable. The packages are on [NuGet](https://www.nuget.org/packages/Varig) and follow [semantic versioning](https://semver.org). A minor version can change Varig's tables, so add a migration when you update: see [Update Varig](docs/articles/postgresql.md#update-varig).

*Varig* is Danish for "lasting" or "durable".

## Quick start

Install the packages:

```bash
dotnet add package Varig
dotnet add package Varig.Npgsql
dotnet add package Varig.Analyzers
```

Write the process as a workflow. Each durable operation has a name that never changes:

```csharp
using Varig;

public sealed class SubscriptionOnboarding(IProvisioning provisioning, IPayments payments)
    : Workflow<OnboardingInput, OnboardingResult>
{
    public override async Task<OnboardingResult> RunAsync(OnboardingInput input, IWorkflowContext context)
    {
        var serviceId = await context.StepAsync(
            "provision",
            step => provisioning.ProvisionAsync(input.CustomerId, step.IdempotencyKey, step.CancellationToken),
            RetryPolicy.Exponential(maxAttempts: 5));

        await context.StepAsync(
            "charge",
            step => payments.ChargeAsync(input.OrderId, step.IdempotencyKey, step.CancellationToken));

        var confirmed = await context.WaitForEventAsync<ProvisionConfirmed>(
            "provision-confirmed", correlationKey: serviceId, timeout: TimeSpan.FromHours(2));
        if (confirmed is null)
        {
            return OnboardingResult.ProvisioningTimedOut;
        }

        await context.SleepAsync("trial-period", TimeSpan.FromDays(14));
        return OnboardingResult.Completed;
    }
}
```

- Varig saves the result of each step in a journal in your database. After a crash, another instance runs the workflow again from the top. A completed step returns its saved result and does not run again.
- A step can run more than once, so give `step.IdempotencyKey` to the services it calls.
- `SleepAsync` and `WaitForEventAsync` park the run in the database. Nothing stays in memory, so a wait of days is safe. `WaitForAnyEventAsync` waits for the first of several events.
- Code outside a step must make the same decisions on every run: read the time from `context.Now`, and do I/O only inside a step. `Varig.Analyzers` warns when workflow code reads the clock, makes a new id or a random number, or does I/O outside a step.

Map Varig's tables in your `DbContext`, then add a migration as usual (`dotnet ef migrations add AddVarig`):

```csharp
using Microsoft.EntityFrameworkCore;
using Varig.EntityFrameworkCore;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyVarig();
}
```

Register the workflow and the store. `AddVarig` also adds a background worker that executes the runs:

```csharp
using Varig;
using Varig.Npgsql;

builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .UseNpgsql<AppDbContext>());
```

On SQL Server or Azure SQL, install `Varig.SqlServer` instead of `Varig.Npgsql`, and call `UseSqlServer`: see [SQL Server](docs/articles/sqlserver.md). To send messages and receive events through RabbitMQ, install `Varig.RabbitMq` and call `UseRabbitMq`: see [RabbitMQ](docs/articles/rabbitmq.md).

Start runs and publish events with `IWorkflowClient`:

```csharp
await client.StartAsync<SubscriptionOnboarding>($"onboarding-{order.Id}", input);
await client.PublishEventAsync(serviceId, new ProvisionConfirmed(serviceId));
```

You choose the workflow id. Starting the same id again returns the existing run, so a retry never starts a second run. To start a run in the same `SaveChanges` as your own data, add it to your `DbContext` with `IDbContextWorkflowStarter`: see [Start a run with your own data](docs/articles/postgresql.md#start-a-run-with-your-own-data).

The [SubscriptionOnboarding sample](samples/SubscriptionOnboarding) is the complete application, with tests. [Getting started](docs/articles/getting-started.md) builds a smaller application step by step. The [docs](docs/articles/index.md) also explain the [concepts](docs/articles/concepts.md), the [determinism rules](docs/articles/determinism.md), [PostgreSQL](docs/articles/postgresql.md), [SQL Server](docs/articles/sqlserver.md), [messaging](docs/articles/messaging.md), [RabbitMQ](docs/articles/rabbitmq.md), [testing](docs/articles/testing.md), and the [analyzers](docs/articles/analyzers.md).

## Packages

| Package | Responsibility |
| --- | --- |
| `Varig` | Runtime, step journal, replay, durable timers, wait for event, retries |
| `Varig.EntityFrameworkCore` | Runs, journals and events in your own `DbContext`, in tables that your migrations create; runs that start in the same `SaveChanges` as your data |
| `Varig.Npgsql` | PostgreSQL work pickup (`FOR UPDATE SKIP LOCKED`) and `LISTEN/NOTIFY` wake-ups |
| `Varig.SqlServer` | SQL Server and Azure SQL work pickup (`UPDLOCK, READPAST`) and deadlock retries |
| `Varig.RabbitMq` | Sends the outbox's messages to RabbitMQ with publisher confirms, and wakes runs with events from your application's queue |
| `Varig.Testing` | In-memory runtime, controllable clock, crash simulation between steps |
| `Varig.Analyzers` | Compile-time warnings for code that breaks workflow determinism |

For an application on [Vulthil.SharedKernel](https://github.com/Vulthil/Vulthil.SharedKernel), that repository has two packages more: `Vulthil.Varig` starts and wakes workflows from commands and domain events, and `Vulthil.Varig.Messaging` connects them to the `Vulthil.Messaging` bus.

## Building

Requires the .NET SDK in [`global.json`](global.json) and the .NET 10 runtime.

```bash
dotnet tool restore
dotnet build -c Release
pwsh ./eng/coverage.ps1 -NoBuild -NoCoverage
```

The PostgreSQL, SQL Server and RabbitMQ tests start their server in a container, so they need Docker.

## Contributing

See [CONTRIBUTING.md](.github/CONTRIBUTING.md).

## License

[MIT](LICENSE)
