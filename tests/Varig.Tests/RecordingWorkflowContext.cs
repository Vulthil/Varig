namespace Varig.Tests;

internal sealed class RecordingWorkflowContext(string workflowId) : IWorkflowContext
{
    public List<RecordedOperation> Operations { get; } = [];

    public string WorkflowId { get; } = workflowId;

    public int WorkflowVersion => 1;

    public DateTimeOffset Now { get; } = DateTimeOffset.UnixEpoch;

    public Task<TResult> StepAsync<TResult>(string name, Func<StepContext, Task<TResult>> action, RetryPolicy? retryPolicy)
    {
        Operations.Add(new RecordedOperation("Step", name, retryPolicy));
        return Task.FromResult(default(TResult)!);
    }

    public Task StepAsync(string name, Func<StepContext, Task> action, RetryPolicy? retryPolicy)
    {
        Operations.Add(new RecordedOperation("Step", name, retryPolicy));
        return Task.CompletedTask;
    }

    public Task SleepAsync(string name, TimeSpan duration)
    {
        Operations.Add(new RecordedOperation("Timer", name));
        return Task.CompletedTask;
    }

    public Task<TEvent?> WaitForEventAsync<TEvent>(string name, string correlationKey, TimeSpan timeout)
        where TEvent : class
    {
        Operations.Add(new RecordedOperation("EventWait", name));
        return Task.FromResult<TEvent?>(null);
    }
}
