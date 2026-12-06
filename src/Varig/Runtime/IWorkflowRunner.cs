using System.Text.Json;

namespace Varig.Runtime;

internal interface IWorkflowRunner
{
    Task<string> RunAsync(string input, IWorkflowContext context, JsonSerializerOptions serializerOptions);
}
