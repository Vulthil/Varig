# Analyzers

The `Varig.Analyzers` package checks workflow code while you build. It warns about code that breaks determinism, so you find the problem before a replay does.

```shell
dotnet add package Varig.Analyzers --prerelease
```

The analyzers run only in the compiler. The package adds no dependency to your application.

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

### What the rule checks

The rule checks every class that derives from `Workflow<TInput, TResult>`: its `RunAsync`, its constructors, and its field and property initializers. It follows calls to the class's own methods, properties and local functions:

- A helper that code outside a step calls is checked like `RunAsync`.
- A helper that only steps call is step code, so it may read the clock.
- A method passed as a step, such as `context.StepAsync("stamp", StampAsync)`, is step code too.

The rule does not follow calls into other classes. If code outside a step calls another class that reads the clock, move that call into a step.

### Change the severity

To make the rule an error, set its severity in `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.VARIG001.severity = error
```
