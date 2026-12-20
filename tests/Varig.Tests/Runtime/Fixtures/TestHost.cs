using Microsoft.Extensions.DependencyInjection;
using Varig.Storage;
using Varig.Testing;

namespace Varig.Tests.Runtime.Fixtures;

internal static class TestHost
{
    public static WorkflowTestHost Create() => Create(static _ => { });

    public static WorkflowTestHost Create(Action<IServiceCollection> configureServices) => WorkflowTestHost.Create(
        varig => varig
            .AddWorkflow<OrderWorkflow>()
            .AddWorkflow<TrialWorkflow>()
            .AddWorkflow<ConfirmationWorkflow>()
            .AddWorkflow<FlakyWorkflow>()
            .AddWorkflow<ClockWorkflow>()
            .AddWorkflow<ParallelWorkflow>()
            .AddWorkflow<DuplicateNameWorkflow>()
            .AddWorkflow<ColonNameWorkflow>()
            .AddWorkflow<CatchAllWorkflow>()
            .AddWorkflow<TripWorkflow>()
            .AddWorkflow<SeveralCompensationsWorkflow>()
            .AddWorkflow<UndoNameWorkflow>()
            .AddWorkflow<ProvisionChildWorkflow>()
            .AddWorkflow<SingleChildWorkflow>()
            .AddWorkflow<TwoChildrenWorkflow>()
            .AddWorkflow<WrongChildResultWorkflow>()
            .AddWorkflow<ChildNameClashWorkflow>()
            .AddWorkflow<BookingWorkflow>()
            .AddWorkflow<SelfCancelingWorkflow>()
            .AddWorkflow<CleanupChildWorkflow>()
            .AddWorkflow<ChildWaitCatchWorkflow>(),
        services =>
        {
            services.AddSingleton<SideEffects>();
            configureServices(services);
        });

    public static SideEffects SideEffects(this WorkflowTestHost host) =>
        host.Services.GetRequiredService<SideEffects>();

    public static IWorkflowStore Store(this WorkflowTestHost host) =>
        host.Services.GetRequiredService<IWorkflowStore>();
}
