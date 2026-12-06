namespace Varig.Tests.Runtime.Fixtures;

internal sealed class FlakyWorkflow(SideEffects effects) : Workflow<FlakyInput, int>
{
    public override async Task<int> RunAsync(FlakyInput input, IWorkflowContext context)
    {
        try
        {
            return await context.StepAsync(
                "call",
                step =>
                {
                    effects.Record($"attempt {step.Attempt}");
                    if (step.Attempt <= input.Failures)
                    {
                        throw new TimeoutException($"Attempt {step.Attempt} timed out.");
                    }

                    return Task.FromResult(step.Attempt);
                },
                RetryPolicy.Fixed(maxAttempts: 3, TimeSpan.FromMinutes(1)));
        }
        catch (StepFailedException) when (input.CatchFailure)
        {
            return -1;
        }
    }
}
