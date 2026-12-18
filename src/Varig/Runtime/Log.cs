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
        Message = "Workflow run '{WorkflowId}' stopped: this instance lost its lease, so another instance can take the run over.")]
    public static partial void LeaseLost(ILogger logger, string workflowId);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Error,
        Message = "Workflow run '{WorkflowId}' stopped because the store failed. It resumes when an instance leases it again.")]
    public static partial void StoreFailed(ILogger logger, Exception exception, string workflowId);

    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Warning,
        Message = "The lease of workflow run '{WorkflowId}' could not be renewed. The engine tries again, and stops the run if the lease expires first.")]
    public static partial void LeaseRenewalFailed(ILogger logger, Exception exception, string workflowId);

    [LoggerMessage(
        EventId = 7,
        Level = LogLevel.Error,
        Message = "The worker could not lease due workflow runs. It tries again in {PollingInterval}.")]
    public static partial void PickupFailed(ILogger logger, Exception exception, TimeSpan pollingInterval);

    [LoggerMessage(
        EventId = 8,
        Level = LogLevel.Error,
        Message = "The worker could not execute workflow run '{WorkflowId}'.")]
    public static partial void ExecutionFailed(ILogger logger, Exception exception, string workflowId);

    [LoggerMessage(
        EventId = 9,
        Level = LogLevel.Warning,
        Message = "The due-run signal failed. The worker looks for due workflow runs again in {PollingInterval}.")]
    public static partial void DueRunSignalFailed(ILogger logger, Exception exception, TimeSpan pollingInterval);

    [LoggerMessage(
        EventId = 10,
        Level = LogLevel.Warning,
        Message = "Workflow run '{WorkflowId}' started on version {RunVersion} of '{WorkflowName}', which is newer than version {Version} on this instance. The run waits for an instance that knows its version.")]
    public static partial void WorkflowVersionUnknown(
        ILogger logger,
        string workflowId,
        int runVersion,
        string workflowName,
        int version);

    [LoggerMessage(
        EventId = 11,
        Level = LogLevel.Error,
        Message = "Workflow run '{WorkflowId}' started on version {RunVersion} of '{WorkflowName}', but this instance supports only versions {MinimumVersion} to {Version}. The run waits until a deploy supports its version again.")]
    public static partial void WorkflowVersionNoLongerSupported(
        ILogger logger,
        string workflowId,
        int runVersion,
        string workflowName,
        int minimumVersion,
        int version);

    [LoggerMessage(
        EventId = 12,
        Level = LogLevel.Warning,
        Message = "Workflow run '{WorkflowId}' failed, so it runs its undo actions before it stores the failure.")]
    public static partial void CompensatingFailedRun(ILogger logger, string workflowId);

    [LoggerMessage(
        EventId = 13,
        Level = LogLevel.Warning,
        Message = "Sending outbox message '{MessageId}' failed on attempt {Attempt}. The relay tries again in {Delay}.")]
    public static partial void MessageSendFailed(ILogger logger, Exception exception, string messageId, int attempt, TimeSpan delay);

    [LoggerMessage(
        EventId = 14,
        Level = LogLevel.Warning,
        Message = "Outbox message '{MessageId}' has the message name '{MessageName}', which this instance does not know. The relay tries again in a minute, because another instance may know it.")]
    public static partial void MessageNameUnknown(ILogger logger, string messageId, string messageName);

    [LoggerMessage(
        EventId = 15,
        Level = LogLevel.Error,
        Message = "The outbox relay could not send the due messages. It tries again in {PollingInterval}.")]
    public static partial void RelayFailed(ILogger logger, Exception exception, TimeSpan pollingInterval);

    [LoggerMessage(
        EventId = 16,
        Level = LogLevel.Information,
        Message = "Workflow run '{WorkflowId}' was canceled, so it runs its undo actions before it stores the cancel.")]
    public static partial void CompensatingCanceledRun(ILogger logger, string workflowId);

    [LoggerMessage(
        EventId = 17,
        Level = LogLevel.Information,
        Message = "Workflow run '{WorkflowId}' of '{WorkflowName}' was canceled.")]
    public static partial void RunCanceled(ILogger logger, string workflowId, string workflowName);

    [LoggerMessage(
        EventId = 18,
        Level = LogLevel.Warning,
        Message = "The cancel request of workflow run '{WorkflowId}' could not be read. The engine reads it again when it next renews the lease.")]
    public static partial void CancelRequestReadFailed(ILogger logger, Exception exception, string workflowId);

    [LoggerMessage(
        EventId = 19,
        Level = LogLevel.Information,
        Message = "The retention deleted {RunCount} finished runs and {EventCount} events.")]
    public static partial void RetentionDeleted(ILogger logger, int runCount, int eventCount);

    [LoggerMessage(
        EventId = 20,
        Level = LogLevel.Warning,
        Message = "The retention could not delete the finished runs and events. It tries again in {CleanupInterval}.")]
    public static partial void RetentionFailed(ILogger logger, Exception exception, TimeSpan cleanupInterval);
}
