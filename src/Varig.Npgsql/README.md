# Varig.Npgsql

Keeps [Varig](https://www.nuget.org/packages/Varig)'s workflow runs in your own PostgreSQL database, through EF Core and the Npgsql provider. It brings `Varig` and `Varig.EntityFrameworkCore` with it.

```shell
dotnet add package Varig.Npgsql --prerelease
```

## Map the tables

Call `ApplyVarig` in `OnModelCreating`, then add a migration as usual, for example `dotnet ef migrations add AddVarig`:

```csharp
using Microsoft.EntityFrameworkCore;
using Varig.EntityFrameworkCore;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyVarig();
}
```

## Register the store

```csharp
using Varig;
using Varig.Npgsql;

builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .UseNpgsql<AppDbContext>());
```

## What it adds

- **Work pickup with `FOR UPDATE SKIP LOCKED`.** Instances that share the database look for due runs at the same time without waiting for each other.
- **Wake-ups with `LISTEN` and `NOTIFY`.** A new run, an event that wakes a run, and a released lease wake the worker of every instance at once. So does a run that your own save stores through `IDbContextWorkflowStarter`, when the save commits. The worker still polls every `PollingInterval`, which finds the runs whose timers came due.
- **Serializable park and publish.** A run that parks while a matching event arrives never misses the event.

Varig uses the EF Core version of your target framework:

| Target framework | EF Core | `Npgsql.EntityFrameworkCore.PostgreSQL` |
| --- | --- | --- |
| `net10.0` | 10 | 10 |
| `net11.0` | 11 | 11 |

## Learn more

- [PostgreSQL](https://vulthil.github.io/Varig/main/articles/postgresql.html): the tables, many instances, and wake-ups.
- [Getting started](https://vulthil.github.io/Varig/main/articles/getting-started.html): a small application on PostgreSQL, step by step.
- [Documentation](https://vulthil.github.io/Varig/) and [source code](https://github.com/Vulthil/Varig)
