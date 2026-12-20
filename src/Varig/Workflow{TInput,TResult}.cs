using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Varig;

/// <summary>
/// A durable workflow: a multi-step process written as one method that resumes where it stopped after a crash,
/// restart, or redeploy.
/// </summary>
/// <typeparam name="TInput">The input the workflow starts with. It is serialized and stored with the run.</typeparam>
/// <typeparam name="TResult">The result the workflow completes with. It is serialized and stored with the run.</typeparam>
/// <remarks>
/// <para>
/// The engine runs <see cref="RunAsync"/> from the top every time it resumes a run. Each durable operation on the
/// <see cref="IWorkflowContext"/> (a step, a timer, or an event wait) is journaled under its name; on a replay, a
/// completed operation returns its journaled result instead of running again, so execution continues at the first
/// operation that has not completed.
/// </para>
/// <para>
/// Code outside the durable operations must therefore make the same decisions on every replay: read the time from
/// <see cref="IWorkflowContext.Now"/>, create identifiers with
/// <see cref="WorkflowContextExtensions.NewGuid(IWorkflowContext, string)"/>, and do I/O, randomness, and anything
/// else with side effects only inside a step.
/// </para>
/// <para>
/// A workflow class can take services through its constructor. The engine creates a new instance for every run it
/// resumes, so the instance holds no state between replays.
/// </para>
/// </remarks>
[SuppressMessage("ApiDesign", "RS0022", Justification = "Workflow has no protected members. Its constructor is private protected so that this class is the only way to derive from it.")]
public abstract class Workflow<TInput, TResult> : Workflow
{
    /// <summary>Runs the workflow, or replays it up to the first durable operation that has not completed.</summary>
    /// <param name="input">The input the run was started with.</param>
    /// <param name="context">The engine's handle to this run, through which all durable operations go.</param>
    /// <returns>The workflow's result, which completes the run.</returns>
    public abstract Task<TResult> RunAsync(TInput input, IWorkflowContext context);

    internal sealed override async Task<string> RunSerializedAsync(string input, IWorkflowContext context, JsonSerializerOptions serializerOptions)
    {
        var result = await RunAsync(JsonSerializer.Deserialize<TInput>(input, serializerOptions)!, context).ConfigureAwait(false);
        return JsonSerializer.Serialize(result, serializerOptions);
    }
}
