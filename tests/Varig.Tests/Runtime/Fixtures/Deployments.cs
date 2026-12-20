using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Varig.Storage;
using Varig.Testing;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class Deployments : IAsyncDisposable
{
    private readonly List<ServiceProvider> _services = [];

    public FakeTimeProvider TimeProvider { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    public InMemoryWorkflowStore Store { get; } = new();

    public SideEffects SideEffects { get; } = new();

    public LogRecorder Logs { get; } = new();

    public Deployment Deploy(Action<VarigBuilder> configureVarig)
    {
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(TimeProvider)
            .AddSingleton<IWorkflowStore>(Store)
            .AddSingleton(SideEffects)
            .AddSingleton<ILoggerFactory>(Logs)
            .AddVarig(varig =>
            {
                varig.WorkerEnabled = false;
                configureVarig(varig);
            })
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        _services.Add(services);
        return new Deployment(services.GetRequiredService<IWorkflowClient>(), services.GetRequiredService<WorkflowEngine>());
    }

    public async Task<WorkflowRun> GetRunAsync(string workflowId) =>
        (await ((IWorkflowStore)Store).GetRunAsync(workflowId, TestContext.Current.CancellationToken))!;

    public Task<IReadOnlyList<JournalEntry>> GetJournalAsync(string workflowId) =>
        ((IWorkflowStore)Store).GetJournalAsync(workflowId, TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        foreach (var services in _services)
        {
            await services.DisposeAsync();
        }
    }
}
