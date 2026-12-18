namespace Varig.Tests.Runtime.Fixtures;

internal sealed class BookingWorkflow(SideEffects effects) : Workflow<BookingInput, string>
{
    public override async Task<string> RunAsync(BookingInput input, IWorkflowContext context)
    {
        var compensation = new Compensation(context);
        await context.StepAsync("book-flight", RecordAsync);
        compensation.Add("cancel-flight", RecordAsync);
        await context.StepAsync("book-hotel", RecordAsync);
        compensation.Add(
            "cancel-hotel",
            async step =>
            {
                await RecordAsync(step);
                if (step.Attempt <= input.HotelCancelFailures)
                {
                    throw new TimeoutException($"Cancel attempt {step.Attempt} timed out.");
                }
            },
            RetryPolicy.Fixed(maxAttempts: 2, TimeSpan.FromMinutes(1)));

        try
        {
            await context.WaitForEventAsync<ProvisionConfirmed>("payment", input.PaymentKey, TimeSpan.FromDays(1));
        }
        catch (WorkflowCanceledException exception) when (input.CatchesCancel)
        {
            await compensation.CompensateAsync();
            await context.StepAsync("notify-customer", RecordAsync);
            return $"canceled: {exception.Reason}";
        }

        await context.StepAsync("issue-tickets", RecordAsync);
        return "booked";
    }

    private Task RecordAsync(StepContext step)
    {
        effects.Record(step.IdempotencyKey);
        return Task.CompletedTask;
    }
}
