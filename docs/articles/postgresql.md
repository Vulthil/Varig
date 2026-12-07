# PostgreSQL

Varig keeps its runs in your own database, next to your own tables. Your `DbContext` maps Varig's tables, and your migrations create them.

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

Then add a migration as usual, for example `dotnet ef migrations add AddVarig`. It creates four tables:

| Table | What it keeps |
| --- | --- |
| `varig_workflow_runs` | One row per run: its input, status, wake time, lease, and result or error |
| `varig_journal_entries` | The journal: one row per durable operation of a run |
| `varig_event_waits` | The events that each parked run waits for |
| `varig_events` | The published events |

## Register the store

Register your `DbContext` with the Npgsql provider, then tell Varig to use it:

```csharp
builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .UseNpgsql<AppDbContext>());
```

Every store call resolves its own `AppDbContext` in a new service scope. Varig's writes therefore never save changes that your code has pending in its own instance.

## EF Core versions

Varig uses the EF Core version of your target framework:

| Target framework | EF Core | `Npgsql.EntityFrameworkCore.PostgreSQL` |
| --- | --- | --- |
| `net10.0` | 10 | 10 |
| `net11.0` | 11 | 11 |

Every EF Core package that your application references itself, such as `Microsoft.EntityFrameworkCore.Design` or another provider, must have the same major version. An application on .NET 11 cannot stay on EF Core 10: the restore fails with `NU1107`.

## Many instances, one database

Instances of your application can share the database and execute runs at the same time:

- A run is leased to one instance at a time. The instance renews the lease while it executes the run. When an instance stops, its lease expires, and another instance takes the run over. Every write for the run carries the lease, so the old instance's writes then fail, and it can never overwrite the newer execution.
- `UseNpgsql` picks up due runs with `SELECT ... FOR UPDATE SKIP LOCKED`. Instances that look for work at the same time do not wait for each other: each one skips the runs that another one is leasing.
- A park and a publish run as serializable transactions. When a run parks while a matching event arrives, the database aborts one of the two, and Varig runs it again. The run therefore never misses the event.

## Wake-ups

`UseNpgsql` wakes the worker with PostgreSQL's `LISTEN` and `NOTIFY`. A run therefore starts as soon as it is due, not at the end of the polling interval.

- A write that makes a run due at once sends a `NOTIFY` in its own transaction: a new run, an event that wakes a parked run, a park that finds a stored event, and a released lease. PostgreSQL delivers the notification when the transaction commits, to every instance that shares the database.
- The worker of each instance listens on one connection of its own. The worker opens it when it first waits, with the settings and credentials of your `DbContext`. A process with `WorkerEnabled = false` does not listen.
- The worker still looks for due runs every `PollingInterval`. Polling finds a run whose timer came due, because no write announces it. It also finds a run whose notification was lost while the listener was not connected.
- When the connection breaks, the listener connects again after five seconds. Then the worker looks for due runs once, because notifications may have been lost. While the connection is quiet, the listener sends a query every 30 seconds, so it finds a dead connection.

`LISTEN` needs a session of its own. Through a connection pooler in transaction mode, such as PgBouncer with `pool_mode = transaction`, the notifications do not reach the listener reliably. Runs then start at the end of the polling interval.

## Other databases

`UseEntityFrameworkCore<AppDbContext>()` keeps runs through any relational EF Core provider. It leases each run to one instance at a time too, but without row locking: instances that look for work at the same time try the same runs, and all but one of them find nothing. It has no wake-ups either: the worker finds due runs by polling. Varig tests it on PostgreSQL only.
