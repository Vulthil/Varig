# Varig.EntityFrameworkCore

Keeps [Varig](https://www.nuget.org/packages/Varig)'s workflow runs in your own database, through EF Core. Your `DbContext` maps Varig's tables, and your migrations create them.

For PostgreSQL, install `Varig.Npgsql` instead, and for SQL Server or Azure SQL, `Varig.SqlServer`. Each brings this package with it, and adds row-locking pickup. `Varig.Npgsql` also adds instant wake-ups.

```shell
dotnet add package Varig.EntityFrameworkCore --prerelease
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
builder.Services.AddDbContext<AppDbContext>(options => /* your provider */);
builder.Services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .UseEntityFrameworkCore<AppDbContext>());
```

- Every store call resolves its own `AppDbContext` in a new service scope, so Varig never saves changes that your code has pending.
- The store works with any relational EF Core provider, and leases each run to one instance at a time. Without a provider package, instances that look for work at the same time try the same runs, and the worker finds due runs by polling. Varig tests the store on PostgreSQL and SQL Server.
- Varig uses the EF Core version of your target framework: EF Core 10 on .NET 10, and EF Core 11 on .NET 11. Your other EF Core packages must have the same major version.

## Start a run with your own data

`IWorkflowClient.StartAsync` stores a run in a transaction of its own. To store it in the same `SaveChanges` as your own data, add it to your `DbContext` with `IDbContextWorkflowStarter`:

```csharp
db.Orders.Add(order);
workflows.AddRun<OrderFulfillment>(db, $"order-{order.Id}", new FulfillmentInput(order.Id));
await db.SaveChangesAsync();
```

- The run and your data commit together, or not at all, also in a transaction of your own.
- When a run with the same id is already stored, the save fails with a `DbUpdateException`, and nothing in it commits.

## Learn more

- [PostgreSQL and the store](https://vulthil.github.io/Varig/main/articles/postgresql.html), with [Start a run with your own data](https://vulthil.github.io/Varig/main/articles/postgresql.html#start-a-run-with-your-own-data)
- [SQL Server](https://vulthil.github.io/Varig/main/articles/sqlserver.html)
- [Documentation](https://vulthil.github.io/Varig/) and [source code](https://github.com/Vulthil/Varig)
