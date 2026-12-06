namespace Varig;

/// <summary>What the engine gives a step's work when it runs it.</summary>
/// <param name="WorkflowId">The id of the run the step belongs to.</param>
/// <param name="StepName">The step's name in the run's journal.</param>
/// <param name="Attempt">The attempt number, starting at 1. A retry after a failure or a crash raises it.</param>
/// <param name="CancellationToken">
/// Canceled when the engine stops running the step, such as when the host shuts down or the run's lease is lost.
/// </param>
public sealed record StepContext(string WorkflowId, string StepName, int Attempt, CancellationToken CancellationToken)
{
    /// <summary>Gets the key to pass to the systems the step changes, so they can recognize a repeated call.</summary>
    /// <value>
    /// <c>{WorkflowId}:{StepName}</c>. It is the same on every attempt, so a call repeated after a crash or a retry
    /// carries the key of the first call. Step names never contain <c>':'</c>, so two steps never share a key.
    /// </value>
    public string IdempotencyKey => $"{WorkflowId}:{StepName}";
}
