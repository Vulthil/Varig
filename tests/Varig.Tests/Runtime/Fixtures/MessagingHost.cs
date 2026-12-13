using Microsoft.Extensions.DependencyInjection;
using Varig.Testing;

namespace Varig.Tests.Runtime.Fixtures;

internal static class MessagingHost
{
    public static WorkflowTestHost Create() => Create(static _ => { });

    public static WorkflowTestHost Create(Action<IServiceCollection> configureServices) => WorkflowTestHost.Create(
        varig => varig
            .AddWorkflow<SignupWorkflow>()
            .AddWorkflow<UnregisteredMessageWorkflow>()
            .AddMessage<WelcomeEmail>()
            .AddEvent<EmailDelivered>(delivered => delivered.AccountId),
        configureServices);
}
