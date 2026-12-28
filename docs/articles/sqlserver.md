# SQL Server

Varig keeps its runs in your own SQL Server or Azure SQL database, next to your own tables. Your `DbContext` maps Varig's tables, and your migrations create them.

## Map the tables

Call `ApplyVarig` in `OnModelCreating`:

```csharp
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyVarig();
    }
}
```

Then add a migration as usual, for example `dotnet ef migrations add AddVarig`. It creates the same five tables as on [PostgreSQL](postgresql.md#map-the-tables). After an update of Varig, add another one: see [Update Varig](postgresql.md#update-varig).

## Register the store

Install `Varig.SqlServer`, register your `DbContext` with the SQL Server provider, then tell Varig to use it:

```csharp
using Varig;
using Varig.SqlServer;

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .UseSqlServer<AppDbContext>());
```

Every store call resolves its own `AppDbContext` in a new service scope. Varig's writes therefore never save changes that your code has pending in its own instance. The one exception is your choice: a run that you [start with your own data](postgresql.md#start-a-run-with-your-own-data) through `IDbContextWorkflowStarter`. It works on SQL Server as it does on PostgreSQL, but the run starts when the worker next polls (see [Wake-ups](#wake-ups)).

Azure SQL Database closes connections from time to time. To retry after such an error, turn on EF Core's retries: `options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure())`. Varig runs its transactions through your `DbContext`'s execution strategy, so the retries cover them too.

## EF Core versions

Varig uses the EF Core version of your target framework:

| Target framework | EF Core | `Microsoft.EntityFrameworkCore.SqlServer` |
| --- | --- | --- |
| `net10.0` | 10 | 10 |
| `net11.0` | 11 | 11 |

Every EF Core package that your application references itself, such as `Microsoft.EntityFrameworkCore.Design`, must have the same major version. Varig also needs a minimum patch version, as on [PostgreSQL](postgresql.md#ef-core-versions).

## Many instances, one database

Instances of your application can share the database and execute runs at the same time:

- A run is leased to one instance at a time, as on [PostgreSQL](postgresql.md#many-instances-one-database).
- `UseSqlServer` picks up due runs with `SELECT TOP (n) ... WITH (UPDLOCK, READPAST, ROWLOCK)`. Instances that look for work at the same time do not wait for each other: each one skips the runs that another one is leasing. The pickup also works when `READ_COMMITTED_SNAPSHOT` is on, which is the default in Azure SQL Database.
- A park and a publish run as serializable transactions. When two transactions wait for each other, SQL Server ends one of them as the deadlock victim, with error 1205. `UseSqlServer` makes Varig run that transaction again, so a run never misses an event, and a publish does not fail because of a deadlock.
- A publish reads the number of the newest run with `NOLOCK`. When a transaction of your application added a run and is still open, events of other runs do not wait for it.

## Wake-ups

SQL Server has no notifications that the worker can listen for. The worker therefore finds due runs by polling, every `PollingInterval`: one second by default. A new run, or a run that an event wakes, starts at the latest one interval later. A shorter interval starts runs sooner, but each instance then queries the database more often.

## Limits

SQL Server limits the size of an index key: 900 bytes for a primary key, and 1,700 bytes for another index. Varig keeps its ids and names as `nvarchar`, two bytes for each character. So the values that share a key must be short:

- A workflow id and the name of a durable operation: at most 450 characters together. The id of a [child workflow](child-workflows.md) holds the id of its parent and the child name, so each level of children uses more of this limit. The id of a [message](messaging.md) that a run sends joins the two with a `:`, so for a send the limit is 449.
- An event type and a correlation key: at most 845 characters together.

A longer value fails its write. When your migration creates the tables, SQL Server shows a warning about these keys. The warning is expected.

## Other databases

`UseEntityFrameworkCore<AppDbContext>()` keeps runs through any relational EF Core provider, as described for [PostgreSQL](postgresql.md#other-databases). On SQL Server, prefer `UseSqlServer`: without it, instances that look for work at the same time try the same runs, a deadlock fails the call instead of running it again, and a publish waits for each open transaction that added a run.
