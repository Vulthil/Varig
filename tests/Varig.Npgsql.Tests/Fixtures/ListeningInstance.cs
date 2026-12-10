using Microsoft.Extensions.DependencyInjection;
using Varig.Shared;
using Varig.Storage;

namespace Varig.Npgsql.Tests.Fixtures;

internal sealed class ListeningInstance : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    private ListeningInstance(ServiceProvider services)
    {
        _services = services;
        Store = services.GetRequiredService<IWorkflowStore>();
        Signal = services.GetRequiredService<IDueRunSignal>();
    }

    public IWorkflowStore Store { get; }

    public IDueRunSignal Signal { get; }

    public static async Task<ListeningInstance> StartAsync(string connectionString, TimeProvider? timeProvider = null)
    {
        var services = new ServiceCollection();
        if (timeProvider is not null)
        {
            services.AddSingleton(timeProvider);
        }

        var instance = new ListeningInstance(
            services.AddPostgresStore(connectionString, StorePickup.RowLocking).BuildServiceProvider());
        await instance.WaitUntilListeningAsync();
        return instance;
    }

    // The listener signals once when it starts to listen, because a notification sent before then reached no one.
    public Task WaitUntilListeningAsync() => WaitForSignalAsync();

    public Task WaitForSignalAsync() => Signal.WaitAsync(TestContext.Current.CancellationToken).WithinHangGuard();

    public ValueTask DisposeAsync() => _services.DisposeAsync();
}
