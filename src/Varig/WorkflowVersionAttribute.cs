namespace Varig;

/// <summary>
/// Sets the version of a workflow, so that a change to the workflow's code can keep the path of runs that started on
/// an earlier version.
/// </summary>
/// <remarks>
/// <para>
/// A run keeps the version its workflow had when the run was created, for the run's whole life. Workflow code reads it
/// from <see cref="IWorkflowContext.WorkflowVersion"/> and branches on it, so a parked run replays the path it took,
/// and a new run takes the new path:
/// </para>
/// <code language="csharp">
/// [WorkflowVersion(2)]
/// public sealed class SubscriptionOnboarding : Workflow&lt;OnboardingInput, OnboardingResult&gt;
/// {
///     public override async Task&lt;OnboardingResult&gt; RunAsync(OnboardingInput input, IWorkflowContext context)
///     {
///         if (context.WorkflowVersion &gt;= 2)
///         {
///             await context.StepAsync("fraud-check", step =&gt; CheckFraudAsync(input, step));
///         }
///         ...
///     }
/// }
/// </code>
/// <para>
/// A workflow without the attribute is version 1.
/// </para>
/// <para>
/// An engine instance executes only runs with a version from <see cref="MinimumVersion"/> to <see cref="Version"/>. It
/// parks any other run for a minute and logs why: the run may be newer, from another instance of a rolling deploy, or
/// older than the code still supports. The run is never failed, so a deploy that supports its version resumes it.
/// </para>
/// </remarks>
/// <param name="version">The workflow's current version, which new runs start on. It is 1 or higher.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WorkflowVersionAttribute(int version) : Attribute
{
    /// <summary>Gets the workflow's current version, which new runs start on.</summary>
    /// <value>1 or higher. Raise it when you change a path that parked runs must keep.</value>
    public int Version { get; } = version;

    /// <summary>Gets or sets the oldest version whose runs the workflow's code can still replay.</summary>
    /// <value>
    /// From 1 to <see cref="Version"/>; 1 by default. Raise it when you remove the code of an old version, after no run
    /// of that version is pending or parked. A run of an older version then waits instead of taking a path it never took.
    /// </value>
    public int MinimumVersion { get; set; } = 1;
}
