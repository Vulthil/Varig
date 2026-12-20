using System.Text.Json;

namespace Varig;

/// <summary>
/// The base of every workflow. A workflow derives from <see cref="Workflow{TInput, TResult}"/>, the only class that can
/// derive from this one.
/// </summary>
/// <remarks>
/// A generic method that takes a workflow type, such as <see cref="IWorkflowClient.StartAsync{TWorkflow}"/>, constrains it
/// to this class, so the compiler rejects a type that is not a workflow. A generic method of your own that passes a
/// workflow type on needs the same constraint: <c>where TWorkflow : Workflow</c>.
/// </remarks>
public abstract class Workflow
{
    private protected Workflow()
    {
    }

    internal abstract Task<string> RunSerializedAsync(string input, IWorkflowContext context, JsonSerializerOptions serializerOptions);
}
