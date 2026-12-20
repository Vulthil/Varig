# Child workflows

A workflow can start another workflow as its *child*, and use the child's result. A child is a run of its own, with its own journal, retries, timers, events and compensation. Use children to split a large process into parts, or to run parts at the same time.

## Run a child and wait for its result

`RunChildAsync<TWorkflow, TResult>` starts the child and parks the parent until the child completes or fails. `TResult` is the result type of the child workflow.

```csharp
public sealed class OrderFulfillment : Workflow<OrderInput, OrderResult>
{
    public override async Task<OrderResult> RunAsync(OrderInput input, IWorkflowContext context)
    {
        var shipmentId = await context.RunChildAsync<Shipping, string>(
            "shipping",
            new ShippingInput(input.OrderId, input.Address));

        return new OrderResult(shipmentId);
    }
}
```

Register the child workflow in `AddVarig`, like every other workflow:

```csharp
services.AddVarig(varig => varig
    .AddWorkflow<OrderFulfillment>()
    .AddWorkflow<Shipping>()
    .UseNpgsql<AppDbContext>());
```

## Run children at the same time

`StartChildAsync` starts the child and returns a `ChildWorkflow<TResult>` at once. Await its `GetResultAsync` later. Start each child before you wait for the first one, and the children run at the same time:

```csharp
var invoicing = await context.StartChildAsync<Invoicing, string>("invoicing", new InvoiceInput(input.OrderId));
var shipping = await context.StartChildAsync<Shipping, string>("shipping", new ShippingInput(input.OrderId, input.Address));

var invoiceId = await invoicing.GetResultAsync();
var shipmentId = await shipping.GetResultAsync();
```

The start and the wait are durable operations of the parent, so await each one before the next one starts. `Task.WhenAll` over two waits fails the run. Await the results one at a time: the parent still waits only as long as the slowest child. A child that finishes before the parent waits for it is not lost. The wait finds its result at once.

## A child is a run of its own

- The id of the child run is `{ParentId}:{ChildName}`, such as `order-42:shipping`. `IWorkflowClient.GetRunAsync` reads it like any other run, and its `ParentWorkflowId` names the parent. The id of a run that you start contains no `:`, so it never takes the id of a child.
- A child starts on the current [version](concepts.md#workflow-versions) of its workflow, like a run from `StartAsync`.
- Any instance can execute the child. Its steps, retries, timers and events work as in any run.
- The child name is the name of a durable operation of the parent. It is unique within the parent's run, contains no `:`, and never changes after runs use it. An enum member can name a child.
- A replay never starts a second child. The parent creates the child before its journal saves the start, so after a crash the replay finds the same child by its id.

## When the child fails

When the child run fails, `GetResultAsync` and `RunChildAsync` throw `ChildWorkflowFailedException`. Its `Error` gives the stored `WorkflowError` of the child, and `ChildWorkflowId` gives the id of the child run. Catch it to handle the failure. An uncaught one fails the parent run.

```csharp
try
{
    await context.RunChildAsync<Shipping, string>("shipping", shippingInput);
}
catch (ChildWorkflowFailedException)
{
    await compensation.CompensateAsync();
    return OrderResult.NotShipped;
}
```

The parent does not undo the steps of a failed child. To undo them, give the child workflow its own [compensation](compensation.md).

A canceled child throws the same exception, and its `Error` has the type `Varig.WorkflowCanceledException`. A cancel of the parent also cancels its unfinished children. See [Cancellation](cancellation.md#children).

## Rules

- `TResult` must be the result type of the child workflow. Another type fails the parent run.
- If the store has a run with the id of the child, but that run is not this parent's child of that workflow, the start fails the parent run.
- Varig reserves the event names that start with `Varig.`. When a child finishes, Varig publishes a `Varig.ChildFinished` event that wakes the parent. `AddEvent` rejects such a name.
- Each level of children adds a `:` and a child name to the id. On SQL Server, a workflow id and an operation name are at most 450 characters together, so keep the names short when children start children. See the [SQL Server limits](sqlserver.md#limits).

## Test a parent and its children

`WorkflowTestHost` executes a parent and its children. Register both workflows in the host. `StartAsync` returns when the parent and its children have completed or parked.

```csharp
await using var host = WorkflowTestHost.Create(varig => varig
    .AddWorkflow<OrderFulfillment>()
    .AddWorkflow<Shipping>());

await host.StartAsync<OrderFulfillment>("order-42", input);

var shipping = await host.GetRunAsync("order-42:shipping");
```

`host.SimulateCrash("shipping", CrashPoint.BeforeSave)` crashes the parent when its journal saves the start of the child `shipping`. See [Testing](testing.md).
