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

Then add a migration as usual, for example `dotnet ef migrations add AddVarig`. It creates five tables:

| Table | What it keeps |
| --- | --- |
| `varig_workflow_runs` | One row per run: its workflow and [version](determinism.md#keep-the-old-path-with-a-workflow-version), input, status, wake time, lease, result or error, and the [trace](monitoring.md#traces) that started it |
| `varig_journal_entries` | The journal: one row per durable operation of a run |
| `varig_event_waits` | The events that each parked run waits for |
| `varig_events` | The published events, each with the [trace](monitoring.md#traces) that published it |
| `varig_outbox` | The [messages](messaging.md) that runs sent and the relay did not send yet, each with the trace of the execution that sent it |

### Update Varig

A minor version of Varig can change its tables. After you update the packages, add a migration, for example `dotnet ef migrations add UpdateVarig`. Apply it before the new version of your application starts.

Version 1.1 adds two columns and an index: each run gets a number, and each event keeps the number of the newest run at the time it arrived.

- The migration writes every row of `varig_workflow_runs` again, and it locks the table until it is done. One million runs took 25 seconds in a test. EF Core stops a command after 30 seconds by default. For a big table, make a script with `dotnet ef migrations script` and run it with a tool of your database, at a quiet moment.
- Instances with version 1.0 keep working on the new tables, so you can deploy one instance after the other.

## Register the store

Register your `DbContext` with the Npgsql provider, then tell Varig to use it:

```csharp
builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .UseNpgsql<AppDbContext>());
```

Every store call resolves its own `AppDbContext` in a new service scope. Varig's writes therefore never save changes that your code has pending in its own instance. The one exception is your choice: a run that you [start with your own data](#start-a-run-with-your-own-data).

## Start a run with your own data

`IWorkflowClient.StartAsync` stores a run in a transaction of its own. When your code saves an order and then starts its workflow, a crash between the two leaves an order without a workflow. To make the two one write, add the run to your own `AppDbContext` with `IDbContextWorkflowStarter`. Your next save stores the run together with your data:

```csharp
app.MapPost("/orders", async (PlaceOrder request, AppDbContext db, IDbContextWorkflowStarter workflows) =>
{
    var order = new Order(request.OrderId, request.CustomerId);
    db.Orders.Add(order);
    workflows.AddRun<OrderFulfillment>(db, $"order-{order.Id}", new FulfillmentInput(order.Id));
    await db.SaveChangesAsync();
    return Results.Accepted();
});
```

- The run and your data commit together, or not at all. When the save fails, no run exists.
- It works in a transaction of your own too. Call `BeginTransactionAsync`, save, and commit: the run exists from the commit. When you roll back, no run exists.
- The workflow id must be unique. When a run with the same id is already stored, the save fails with a `DbUpdateException`, and nothing in it commits, your data included. This differs from `StartAsync`, which returns the existing run.
- After the save, the worker of every instance starts the run at once. `UseNpgsql` adds a save interceptor to your `AppDbContext` that sends a `NOTIFY` (see [Wake-ups](#wake-ups)). The interceptor is in every instance that the services create: with `AddDbContext`, `AddDbContextPool`, or `AddDbContextFactory`. In an instance that you create with `new`, the run starts when the worker next polls.

## EF Core versions

Varig uses the EF Core version of your target framework:

| Target framework | EF Core | `Npgsql.EntityFrameworkCore.PostgreSQL` |
| --- | --- | --- |
| `net10.0` | 10 | 10 |
| `net11.0` | 11 | 11 |

Every EF Core package that your application references itself, such as `Microsoft.EntityFrameworkCore.Design` or another provider, must have the same major version. An application on .NET 11 cannot stay on EF Core 10: the restore fails with `NU1107`.

Varig also needs a minimum patch version. Varig 1.1 needs EF Core 10.0.15 or later on `net10.0`, and 11.0.1 or later on `net11.0`. NuGet picks a version that fits, unless your application sets a lower one. Then the restore fails with `NU1605`, or with `NU1109` when `Directory.Packages.props` sets it. Raise your version to fix it. The *Dependencies* tab of [`Varig.EntityFrameworkCore`](https://www.nuget.org/packages/Varig.EntityFrameworkCore#dependencies-body-tab) on NuGet shows the minimum of each Varig version.

## Many instances, one database

Instances of your application can share the database and execute runs at the same time:

- A run is leased to one instance at a time. The instance renews the lease while it executes the run. When an instance stops, its lease expires, and another instance takes the run over. Every write for the run carries the lease, so the old instance's writes then fail, and it can never overwrite the newer execution.
- `UseNpgsql` picks up due runs with `SELECT ... FOR UPDATE SKIP LOCKED`. Instances that look for work at the same time do not wait for each other: each one skips the runs that another one is leasing.
- A park and a publish run as serializable transactions. When a run parks while a matching event arrives, the database aborts one of the two, and Varig runs it again. The run therefore never misses the event.
- PostgreSQL can also abort transactions of different runs, because it looks for conflicts per page of an index. The transactions that an instance runs again take turns, so they do not abort each other. Many events that arrive at the same moment therefore take a little longer instead of failing.

## Wake-ups

`UseNpgsql` wakes the worker with PostgreSQL's `LISTEN` and `NOTIFY`. A run therefore starts as soon as it is due, not at the end of the polling interval.

- A write that makes a run due at once sends a `NOTIFY` in its own transaction: a new run, an event that wakes a parked run, a park that finds a stored event, and a released lease. PostgreSQL delivers the notification when the transaction commits, to every instance that shares the database.
- A save of your own that adds a run through `IDbContextWorkflowStarter` sends a `NOTIFY` too. In a transaction of your own, it goes out when you commit, and never when you roll back. Without one, it goes out just after the save commits. When that `NOTIFY` fails, the save still succeeds: Varig logs a warning, and the worker finds the run when it next polls.
- The worker of each instance listens on one connection of its own. The worker opens it when it first waits, with the settings and credentials of your `DbContext`. A process with `WorkerEnabled = false` does not listen.
- The worker still looks for due runs every `PollingInterval`. Polling finds a run whose timer came due, because no write announces it. It also finds a run whose notification was lost while the listener was not connected.
- When the connection breaks, the listener connects again after five seconds. Then the worker looks for due runs once, because notifications may have been lost. While the connection is quiet, the listener sends a query every 30 seconds, so it finds a dead connection.

`LISTEN` needs a session of its own. Through a connection pooler in transaction mode, such as PgBouncer with `pool_mode = transaction`, the notifications do not reach the listener reliably. Runs then start at the end of the polling interval.

## Other databases

`UseEntityFrameworkCore<AppDbContext>()` keeps runs through any relational EF Core provider. It leases each run to one instance at a time too, but without row locking: instances that look for work at the same time try the same runs, and all but one of them find nothing. It has no wake-ups either: the worker finds due runs by polling, also the runs that you [start with your own data](#start-a-run-with-your-own-data). Varig tests it on PostgreSQL and SQL Server. For SQL Server, use [`UseSqlServer`](sqlserver.md) instead.
