using Microsoft.Extensions.Logging;

namespace Varig.Runtime;

internal static partial class Log
{
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Attempt {Attempt} of step '{StepName}' in workflow run '{WorkflowId}' failed.")]
    public static partial void StepAttemptFailed(
        ILogger logger,
        Exception exception,
        string workflowId,
        string stepName,
        int attempt);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Error,
        Message = "Workflow run '{WorkflowId}' of '{WorkflowName}' failed.")]
    public static partial void RunFailed(ILogger logger, Exception exception, string workflowId, string workflowName);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Error,
        Message = "Workflow run '{WorkflowId}' needs the workflow '{WorkflowName}', which is not registered on this instance.")]
    public static partial void WorkflowNotRegistered(ILogger logger, string workflowId, string workflowName);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Warning,
        Message = "Workflow run '{WorkflowId}' stopped: another instance holds its lease now.")]
    public static partial void LeaseLost(ILogger logger, string workflowId);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Error,
        Message = "Workflow run '{WorkflowId}' stopped because the store failed. It resumes when an instance leases it again.")]
    public static partial void StoreFailed(ILogger logger, Exception exception, string workflowId);
}
