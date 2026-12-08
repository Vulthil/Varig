namespace Varig.Runtime;

internal sealed record UndoAction(Compensation Owner, string Name, Func<StepContext, Task> Action, RetryPolicy? RetryPolicy);
