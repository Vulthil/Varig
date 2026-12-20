using System.Threading.Channels;
using Varig.Shared;

namespace Varig.RabbitMq.Tests.Fixtures;

internal sealed class RecordingClient(IWorkflowClient client) : IWorkflowClient
{
    private readonly Channel<ReceivedEvent> _received = Channel.CreateUnbounded<ReceivedEvent>();
    private readonly Channel<object> _attempts = Channel.CreateUnbounded<object>();
    private int _failuresLeft;
    private volatile bool _blocking;
    private volatile TaskCompletionSource? _hold;

    public void FailNextReceives(int count) => _failuresLeft = count;

    public void BlockReceives() => _blocking = true;

    // Unlike a blocked receive, a held one ignores cancellation, as a store write that is already under way does.
    public void HoldReceives() => _hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ReleaseReceives() => _hold?.TrySetResult();

    public Task<ReceivedEvent> ReadReceivedAsync() =>
        _received.Reader.ReadAsync(TestContext.Current.CancellationToken).WithinHangGuard();

    public Task<object> ReadAttemptAsync() =>
        _attempts.Reader.ReadAsync(TestContext.Current.CancellationToken).WithinHangGuard();

    public bool HasReceived() => _received.Reader.TryPeek(out _);

    public async Task<int> ReceiveEventAsync<TEvent>(TEvent workflowEvent, string? messageId, CancellationToken cancellationToken = default)
        where TEvent : class
    {
        _attempts.Writer.TryWrite(workflowEvent);
        if (_blocking)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        var storeCancellationToken = cancellationToken;
        if (_hold is { } hold)
        {
            await hold.Task;
            storeCancellationToken = CancellationToken.None;
        }

        if (Interlocked.Decrement(ref _failuresLeft) >= 0)
        {
            throw new InvalidOperationException("The store is down.");
        }

        var woken = await client.ReceiveEventAsync(workflowEvent, messageId, storeCancellationToken);
        _received.Writer.TryWrite(new ReceivedEvent(workflowEvent, messageId));
        return woken;
    }

    public Task<WorkflowRun> StartAsync<TWorkflow>(string workflowId, object input, CancellationToken cancellationToken = default)
        where TWorkflow : Workflow =>
        client.StartAsync<TWorkflow>(workflowId, input, cancellationToken);

    public Task<WorkflowRun> StartRunAsync(WorkflowRun run, CancellationToken cancellationToken = default) =>
        client.StartRunAsync(run, cancellationToken);

    public Task<int> PublishEventAsync<TEvent>(string correlationKey, TEvent workflowEvent, CancellationToken cancellationToken = default)
        where TEvent : class =>
        client.PublishEventAsync(correlationKey, workflowEvent, cancellationToken);

    public Task<bool> CancelAsync(string workflowId, string? reason = null, CancellationToken cancellationToken = default) =>
        client.CancelAsync(workflowId, reason, cancellationToken);

    public Task<bool> DeleteRunAsync(string workflowId, CancellationToken cancellationToken = default) =>
        client.DeleteRunAsync(workflowId, cancellationToken);

    public Task<WorkflowRun?> GetRunAsync(string workflowId, CancellationToken cancellationToken = default) =>
        client.GetRunAsync(workflowId, cancellationToken);

    public Task<TResult> GetResultAsync<TResult>(string workflowId, CancellationToken cancellationToken = default) =>
        client.GetResultAsync<TResult>(workflowId, cancellationToken);
}
