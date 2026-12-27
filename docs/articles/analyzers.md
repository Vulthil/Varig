# Analyzers

The `Varig.Analyzers` package checks workflow code while you build. It warns about code that breaks determinism, so you find the problem before a replay does.

```shell
dotnet add package Varig.Analyzers --prerelease
```

The analyzers run only in the compiler. The package adds no dependency to your application.

| Rule | Reports, outside a step | Instead |
| --- | --- | --- |
| [VARIG001](#varig001) | A clock read, such as `DateTime.UtcNow` | Read `context.Now`. |
| [VARIG002](#varig002) | A new id: `Guid.NewGuid()` or `Guid.CreateVersion7()` | Call `context.NewGuid(name)`. |
| [VARIG003](#varig003) | A random number: `Random.Shared`, `new Random()` or `RandomNumberGenerator` | Make the number in a step. |
| [VARIG004](#varig004) | I/O: `HttpClient`, files, databases, sockets or processes | Do the I/O in a step. |

Every rule is a warning. All rules check the same code: see [What the rules check](#what-the-rules-check).

The compiler also reports [VARIG9001](#varig9001) when code uses the store contract, with or without this package.

## VARIG001

**Read the time from context.Now in workflow code.** Severity: warning.

The rule reports workflow code that reads the clock outside a step:

- `DateTime.Now`, `DateTime.UtcNow` and `DateTime.Today`
- `DateTimeOffset.Now` and `DateTimeOffset.UtcNow`
- `TimeProvider.GetUtcNow()` and `TimeProvider.GetLocalNow()`

### Why

Varig runs a workflow's code again on every replay. A clock read returns another time on a replay, so the workflow can take another branch than the first execution did. `context.Now` returns the same time on every replay.

### How to fix

Read `context.Now` instead. When a step needs the current time, for example to stamp a record, read the clock inside the step. The journal saves the step's result, so a replay gets the same time back.

```csharp
// VARIG001: a replay reads another time, and can take the other branch.
if (DateTimeOffset.UtcNow > input.Deadline)
{
    return OnboardingOutcome.Expired;
}

// The same time on every replay.
if (context.Now > input.Deadline)
{
    return OnboardingOutcome.Expired;
}

// A step may read the clock: the journal keeps its result.
var stampedAt = await context.StepAsync("stamp", _ => Task.FromResult(DateTimeOffset.UtcNow));
```

## VARIG002

**Make new ids with context.NewGuid in workflow code.** Severity: warning.

The rule reports workflow code that makes a new id outside a step:

- `Guid.NewGuid()`
- `Guid.CreateVersion7()`, also with a time such as `Guid.CreateVersion7(context.Now)`

### Why

A replay makes another id. The workflow then sends another id to a service, or stores another key, than the first execution did. A version 7 GUID has random bits after its timestamp, so it is a new id on every call, also with a fixed time. `context.NewGuid(name)` derives the id from the workflow id and the name, so the same run and name always give the same id.

### How to fix

Call `context.NewGuid(name)`, with a name that no other id in the run uses. When a step needs an id, make it inside the step, or give the step an id from `context.NewGuid`.

```csharp
// VARIG002: a replay makes another id.
var invoiceId = Guid.NewGuid();

// The same id on every replay.
var invoiceId = context.NewGuid("invoice-id");
```

## VARIG003

**Make random numbers inside a step.** Severity: warning.

The rule reports workflow code that makes a random number outside a step:

- `Random.Shared`
- `new Random()` without a seed
- every method and property of `RandomNumberGenerator`, such as `RandomNumberGenerator.GetInt32(10)`

### Why

A replay gets another number, so the workflow can take another branch than the first execution did. A step saves its result in the journal, so a number that a step makes is the same on every replay.

### How to fix

Make the number in a step:

```csharp
// VARIG003: a replay can pick the other variant.
var variant = Random.Shared.Next(2);

// The journal keeps the step's result, so every replay gets the same variant.
var variant = await context.StepAsync("pick-variant", _ => Task.FromResult(Random.Shared.Next(2)));
```

A `Random` with a seed gives the same numbers for the same seed, so the rule does not report `new Random(seed)`. Take the seed from the input. .NET does not promise the same numbers for a seed in a later major version, so a run that parks across a .NET upgrade can get other numbers. When that matters, make the number in a step.

The rule reports where a workflow creates or reads a `Random`, not each call to it. It does not check a `Random` that the workflow gets from somewhere else, such as its constructor.

## VARIG004

**Do I/O inside a step.** Severity: warning.

The rule reports workflow code that uses an I/O type outside a step: a call to one of its methods, a use of one of its properties, or an extension method on it. It knows these types, and every type that derives from them or implements them:

| Kind | Types |
| --- | --- |
| HTTP | `HttpClient`, with extension methods such as `GetFromJsonAsync` |
| Files | `File`, `Directory`, `FileInfo` and `DirectoryInfo` (`FileSystemInfo`), `FileStream` |
| Databases | EF Core's `DbContext`; `IDbConnection` and `IDbCommand`, such as `SqlConnection`, `NpgsqlConnection` and Dapper's extension methods; `DbDataSource` |
| Network | `Socket`, `TcpClient`, `UdpClient` |
| Processes | `Process` |

To create a client or a connection does no I/O, so the rule does not report `new HttpClient()` or `new SqlConnection(...)`. It reports `new FileStream(...)`, because that opens the file.

### Why

Code outside a step runs again on every replay, and so does its I/O. A replay sends the HTTP request again, or reads a row that changed after the first execution, and can take another branch. A step runs its work at least once and saves the result in the journal, so a replay reads the saved result and does not do the work again.

### How to fix

Move the I/O into a step. Give `step.IdempotencyKey` to a service that changes data, so that the service can recognize a second call of the same step.

```csharp
// VARIG004: every replay sends the request again.
var quote = await http.GetFromJsonAsync<Quote>($"quotes/{input.OrderId}");

// The journal keeps the quote, so a replay does not send the request again.
var quote = await context.StepAsync("get-quote", step =>
    http.GetFromJsonAsync<Quote>($"quotes/{input.OrderId}", step.CancellationToken));
```

### What the rule does not check

- Your own services, such as `IPayments.ChargeAsync`. The rule cannot know which of them do I/O. Call them in a step.
- I/O types that are not on the list, such as a message bus client or a cloud SDK.
- `Console` and logging. A log line outside a step is written again on every replay, but it does not change a decision.

The rule reports every member of a listed type, also a few that do no I/O, such as `FileInfo.Name`. Move that code into the step too.

## What the rules check

The rules check every class that derives from `Workflow<TInput, TResult>`: its `RunAsync`, its constructors, and its field and property initializers. They follow calls to the class's own methods, properties and local functions:

- A helper that code outside a step calls is checked like `RunAsync`.
- A helper that only steps call is step code, so the rules do not check it.
- A method passed as a step, such as `context.StepAsync("stamp", StampAsync)`, is step code too.
- An undo action of a `Compensation`, such as `compensation.Add("refund", step => ...)`, runs as a step, so it is step code.

The rules do not follow calls into other classes. If code outside a step calls another class that reads the clock or does I/O, move that call into a step.

## Change the severity

To make a rule an error, or to turn it off, set its severity in `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.VARIG001.severity = error
dotnet_diagnostic.VARIG004.severity = none
```

## VARIG9001

The store contract is experimental. Code that uses it gets error VARIG9001 from the compiler. The contract is:

- `IWorkflowStore`, and the types in `Varig.Storage` that only a store uses, such as `WorkflowLease`, `EventWait` and `OutboxMessage`.
- The provider hooks in `Varig.EntityFrameworkCore`: `IRunPickupQuery`, `RunTableIdentifiers`, `IDueRunNotification`, `ITransactionRollbackDetector` and `INewestRunNumberQuery`.

### Why

A storage provider implements the contract. When a new feature needs the store, a minor version of Varig can add or change a member of it. Varig's own stores change with it, in the same release. Your application never needs the contract, so its code does not break.

### How to fix

Use the application API instead:

| Instead of | Call |
| --- | --- |
| `IWorkflowStore.CreateRunAsync` for a run you built earlier | `IWorkflowClient.StartRunAsync` |
| `IWorkflowStore.DeleteFinishedRunsAsync` and `DeleteEventsAsync` | `WorkflowEngine.DeleteExpiredRunsAsync` |
| `IWorkflowStore.GetJournalAsync` in a test | `WorkflowTestHost.GetJournalAsync` |

If you write a store of your own, turn VARIG9001 off in the store's project:

```xml
<PropertyGroup>
  <NoWarn>$(NoWarn);VARIG9001</NoWarn>
</PropertyGroup>
```

Then check the store against the contract tests of Varig's own stores, `tests/Shared/WorkflowStoreContractTests.cs` in the Varig repository, at every Varig update.
