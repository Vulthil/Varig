using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Varig.Shared;
using Varig.Storage;
using Varig.Testing;

namespace Varig.RabbitMq.Tests.Fixtures;

internal sealed class RabbitMqInstance : IAsyncDisposable
{
    public const string QueueName = "orders";

    private readonly ServiceProvider _services;

    private RabbitMqInstance(ServiceProvider services, FakeTimeProvider timeProvider)
    {
        _services = services;
        TimeProvider = timeProvider;
        Client = (RecordingClient)services.GetRequiredService<IWorkflowClient>();
        Engine = services.GetRequiredService<WorkflowEngine>();
        Consumer = services.GetServices<IHostedService>().OfType<RabbitMqConsumer>().Single();
    }

    public FakeTimeProvider TimeProvider { get; }

    public RecordingClient Client { get; }

    public WorkflowEngine Engine { get; }

    public RabbitMqConsumer Consumer { get; }

    public IServiceProvider Services => _services;

    public static RabbitMqInstance Create(
        string? connectionString,
        Action<RabbitMqBuilder>? configureRabbitMq = null,
        Action<VarigBuilder>? configureVarig = null,
        Action<IServiceCollection>? configureServices = null,
        FakeTimeProvider? timeProvider = null)
    {
        timeProvider ??= new FakeTimeProvider();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(timeProvider);
        services.AddSingleton<IWorkflowStore>(new InMemoryWorkflowStore());
        configureServices?.Invoke(services);
        services.AddVarig(varig =>
        {
            (configureVarig ?? AddOrders)(varig);
            varig.UseRabbitMq(rabbit =>
            {
                rabbit.ConnectionString = connectionString;
                rabbit.QueueName = QueueName;
                rabbit.Receive<PaymentReceived>();
                configureRabbitMq?.Invoke(rabbit);
            });
        });
        var client = services.Single(descriptor => descriptor.ServiceType == typeof(IWorkflowClient));
        services.Replace(ServiceDescriptor.Singleton<IWorkflowClient>(provider =>
            new RecordingClient((IWorkflowClient)client.ImplementationFactory!(provider))));
        return new RabbitMqInstance(services.BuildServiceProvider(), timeProvider);
    }

    public static void AddOrders(VarigBuilder varig)
    {
        varig.AddWorkflow<OrderWorkflow>();
        varig.AddEvent<PaymentReceived>(payment => payment.OrderId);
        varig.AddMessage<ShipOrder>();
    }

    public async Task StartConsumerAsync()
    {
        await Consumer.StartAsync(TestContext.Current.CancellationToken);

        // The consumer's background task ends when the queue is declared and consumed, so a message published after
        // it reaches the queue.
        await Consumer.ExecuteTask!.WithinHangGuard();
    }

    public async Task<WorkflowRun> RunUntilIdleAsync(string workflowId)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var executed = 1;
        while (executed > 0)
        {
            executed = await Engine.ExecuteDueRunsAsync(1, cancellationToken);
        }

        return (await Client.GetRunAsync(workflowId, cancellationToken))!;
    }

    public async ValueTask DisposeAsync()
    {
        // A consumer that cannot stop fails the test, instead of hanging the test run.
        await Consumer.StopAsync(CancellationToken.None).WithinHangGuard();
        await _services.DisposeAsync();
    }
}
