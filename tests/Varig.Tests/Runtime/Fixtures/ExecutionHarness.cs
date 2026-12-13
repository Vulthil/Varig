using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Varig.Messaging;
using Varig.Runtime;
using Varig.Shared;
using Varig.Storage;

namespace Varig.Tests.Runtime.Fixtures;

internal sealed class ExecutionHarness : IAsyncDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _services;

    public ExecutionHarness(
        Action<VarigBuilder>? configure = null,
        IDueRunSignal? dueRunSignal = null,
        IMessageTransport? transport = null)
    {
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(TimeProvider)
            .AddSingleton<IWorkflowStore>(Store)
            .AddSingleton<StepGate>();
        if (dueRunSignal is not null)
        {
            services.AddSingleton(dueRunSignal);
        }

        if (transport is not null)
        {
            services.AddSingleton(transport);
        }

        _services = services
            .AddVarig(varig =>
            {
                varig.AddWorkflow<GatedWorkflow>();
                configure?.Invoke(varig);
            })
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        Gate = _services.GetRequiredService<StepGate>();
        Client = _services.GetRequiredService<IWorkflowClient>();
        Engine = _services.GetRequiredService<WorkflowEngine>();
        Worker = _services.GetServices<IHostedService>().OfType<WorkflowWorker>().Single();
        Relay = _services.GetServices<IHostedService>().OfType<MessageRelay>().Single();
    }

    public ObservableTimeProvider TimeProvider { get; } = new(Start);

    public ObservedStore Store { get; } = new();

    public StepGate Gate { get; }

    public IWorkflowClient Client { get; }

    public WorkflowEngine Engine { get; }

    public BackgroundService Worker { get; }

    public BackgroundService Relay { get; }

    public Task StartRunsAsync(params string[] workflowIds) =>
        Task.WhenAll(workflowIds.Select(workflowId =>
            Client.StartAsync<GatedWorkflow>(workflowId, "input", TestContext.Current.CancellationToken)));

    public ValueTask DisposeAsync() => _services.DisposeAsync();
}
