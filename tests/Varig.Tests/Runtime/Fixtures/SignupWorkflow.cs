namespace Varig.Tests.Runtime.Fixtures;

internal sealed class SignupWorkflow : Workflow<SignupInput, string>
{
    public override async Task<string> RunAsync(SignupInput input, IWorkflowContext context)
    {
        await context.SendAsync("welcome", new WelcomeEmail(input.AccountId, input.Email));
        var delivered = await context.WaitForEventAsync<EmailDelivered>("delivered", input.AccountId, TimeSpan.FromHours(1));
        return delivered?.Status ?? "not delivered";
    }
}
