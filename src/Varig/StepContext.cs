namespace Varig;

/// <summary>What the engine gives a step's work when it runs it.</summary>
public sealed record StepContext
{
    /// <summary>Gets the id of the run the step belongs to.</summary>
    /// <value>The workflow id.</value>
    public required string WorkflowId { get; init; }

    /// <summary>Gets the step's name in the run's journal.</summary>
    /// <value>The name the workflow gave the step.</value>
    public required string StepName { get; init; }

    /// <summary>Gets the number of the attempt that runs now.</summary>
    /// <value>1 on the first attempt. A retry after a failure or a crash raises it.</value>
    public required int Attempt { get; init; }

    /// <summary>Gets the token that tells the step to stop.</summary>
    /// <value>
    /// Canceled when the engine stops running the step, such as when the host shuts down or the run's lease is lost.
    /// </value>
    public required CancellationToken CancellationToken { get; init; }

    /// <summary>Gets the key to pass to the systems the step changes, so they can recognize a repeated call.</summary>
    /// <value>
    /// <c>{WorkflowId}:{StepName}</c>. It is the same on every attempt, so a call repeated after a crash or a retry
    /// carries the key of the first call. Step names never contain <c>':'</c>, so two steps never share a key.
    /// </value>
    public string IdempotencyKey => $"{WorkflowId}:{StepName}";
}
