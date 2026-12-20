namespace Varig.Tests.Runtime.Fixtures;

internal sealed class Deployment(IWorkflowClient client, WorkflowEngine engine)
{
    private const int MaxExecutions = 100;

    public IWorkflowClient Client { get; } = client;

    public async Task StartAsync<TWorkflow>(string workflowId)
        where TWorkflow : Workflow
    {
        await Client.StartAsync<TWorkflow>(workflowId, "input", TestContext.Current.CancellationToken);
        await RunUntilIdleAsync();
    }

    public async Task RunUntilIdleAsync()
    {
        for (var execution = 0; execution < MaxExecutions; execution++)
        {
            if (await engine.ExecuteDueRunsAsync(1, TestContext.Current.CancellationToken) == 0)
            {
                return;
            }
        }

        throw new InvalidOperationException($"The runs were still due after {MaxExecutions} executions.");
    }
}
