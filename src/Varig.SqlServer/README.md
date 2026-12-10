# Varig.SqlServer

Keeps [Varig](https://www.nuget.org/packages/Varig)'s workflow runs in your own SQL Server or Azure SQL database, through EF Core and the SQL Server provider. It brings `Varig` and `Varig.EntityFrameworkCore` with it.

```shell
dotnet add package Varig.SqlServer --prerelease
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
using Varig.SqlServer;

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .UseSqlServer<AppDbContext>());
```

## What it adds

- **Work pickup with `UPDLOCK` and `READPAST`.** Instances that share the database look for due runs at the same time without waiting for each other. This also works with `READ_COMMITTED_SNAPSHOT` on, the default in Azure SQL Database.
- **Deadlock retries.** When SQL Server ends one of Varig's transactions as a deadlock victim, Varig runs it again.
- **Serializable park and publish.** A run that parks while a matching event arrives never misses the event.

SQL Server has no notifications for the worker to listen for, so the worker finds due runs by polling, every `PollingInterval` (one second by default).

Varig uses the EF Core version of your target framework:

| Target framework | EF Core | `Microsoft.EntityFrameworkCore.SqlServer` |
| --- | --- | --- |
| `net10.0` | 10 | 10 |
| `net11.0` | 11 | 11 |

## Learn more

- [SQL Server](https://vulthil.github.io/Varig/main/articles/sqlserver.html): the pickup, deadlocks, polling, and the size limits of ids and keys.
- [Getting started](https://vulthil.github.io/Varig/main/articles/getting-started.html): a small application, step by step.
- [Documentation](https://vulthil.github.io/Varig/) and [source code](https://github.com/Vulthil/Varig)
