namespace Varig.Tests.Runtime.Fixtures;

internal sealed class TripWorkflow(SideEffects effects) : Workflow<TripInput, string>
{
    public override async Task<string> RunAsync(TripInput input, IWorkflowContext context)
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

        if (input.BookingIsFinal)
        {
            compensation.Clear();
        }

        try
        {
            await context.StepAsync("pay", async step =>
            {
                await RecordAsync(step);
                throw new InvalidOperationException("The card was declined.");
            });
        }
        catch (StepFailedException) when (input.Handling == FailureHandling.Compensate)
        {
            await compensation.CompensateAsync();
            return "cancelled";
        }
        catch (StepFailedException) when (input.Handling == FailureHandling.CompensateAndRethrow)
        {
            await compensation.CompensateAsync();
            throw;
        }
        catch (StepFailedException) when (input.Handling == FailureHandling.Ignore)
        {
            return "unpaid";
        }

        return "booked";
    }

    private Task RecordAsync(StepContext step)
    {
        effects.Record(step.IdempotencyKey);
        return Task.CompletedTask;
    }
}
