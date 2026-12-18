namespace Varig.Storage;

/// <summary>Where a workflow run is in its life.</summary>
public enum WorkflowStatus
{
    /// <summary>The run is new or ready to resume, and is due at <see cref="WorkflowRun.WakeAt"/>.</summary>
    Pending = 0,

    /// <summary>
    /// The run waits for a timer or an event. It is due at <see cref="WorkflowRun.WakeAt"/>, or earlier when a matching
    /// event arrives.
    /// </summary>
    Parked = 1,

    /// <summary>The workflow returned a result.</summary>
    Completed = 2,

    /// <summary>The workflow threw an exception it did not catch.</summary>
    Failed = 3,

    /// <summary>
    /// A <see cref="WorkflowCanceledException"/> left the workflow, most often because the run was canceled with
    /// <see cref="IWorkflowClient.CancelAsync"/>.
    /// </summary>
    Canceled = 4,
}
