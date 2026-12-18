namespace Varig.Runtime;

internal static class TelemetryTags
{
    public const string WorkflowName = "varig.workflow.name";
    public const string WorkflowId = "varig.workflow.id";
    public const string WorkflowVersion = "varig.workflow.version";
    public const string StepName = "varig.step.name";
    public const string StepAttempt = "varig.step.attempt";
    public const string ExecutionOutcome = "varig.execution.outcome";
    public const string RunStatus = "varig.run.status";
    public const string MessageName = "varig.message.name";
    public const string MessageId = "varig.message.id";
    public const string EventName = "varig.event.name";
    public const string CorrelationKey = "varig.event.correlation_key";
    public const string ErrorType = "error.type";
}
