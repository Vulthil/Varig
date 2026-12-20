namespace Varig;

/// <summary>
/// Builds a new run the way <see cref="IWorkflowClient.StartAsync{TWorkflow}"/> does, without storing it. An application
/// uses it to decide on a run now and start it later with <see cref="IWorkflowClient.StartRunAsync"/>. A store package
/// uses it to add a run to a write of its own, such as one in the application's own transaction.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="VarigServiceCollectionExtensions.AddVarig"/> registers it. The run it builds is pending and due at once: its
/// <see cref="WorkflowRun.CreatedAt"/> and <see cref="WorkflowRun.WakeAt"/> are the current time of the registered
/// <see cref="TimeProvider"/>, to the microsecond, and its input is serialized with Varig's JSON settings. It keeps the
/// trace context of the current <see cref="System.Diagnostics.Activity"/> in <see cref="WorkflowRun.TraceParent"/>, so its
/// executions show in the trace of the code that created it.
/// </para>
/// <para>
/// Varig adds a member to this interface only with a default implementation, so a class of your own that implements it,
/// such as a test double, still compiles after an update.
/// </para>
/// </remarks>
public interface IWorkflowRunFactory
{
    /// <summary>Builds a new pending run of a registered workflow.</summary>
    /// <typeparam name="TWorkflow">The workflow to run. It must be registered with <see cref="VarigBuilder.AddWorkflow{TWorkflow}()"/>.</typeparam>
    /// <param name="workflowId">
    /// The run's id, chosen by the caller, such as an order id. It must be unique in the store, and contains no
    /// <c>':'</c>, which Varig keeps for the ids of child workflows.
    /// </param>
    /// <param name="input">The run's input. Its type must be the workflow's <c>TInput</c>.</param>
    /// <returns>The run, ready to store.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="workflowId"/> is empty or contains <c>':'</c>, or <paramref name="input"/> is not the workflow's
    /// input type.
    /// </exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="TWorkflow"/> is not registered.</exception>
    WorkflowRun CreateRun<TWorkflow>(string workflowId, object input)
        where TWorkflow : Workflow;
}
