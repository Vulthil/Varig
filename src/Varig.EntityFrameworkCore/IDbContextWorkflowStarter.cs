using Microsoft.EntityFrameworkCore;

namespace Varig.EntityFrameworkCore;

/// <summary>
/// Adds a new workflow run to the application's own <see cref="DbContext"/>, so the run commits in the same
/// <see cref="DbContext.SaveChangesAsync(CancellationToken)"/>, and the same transaction, as the application's data, or
/// not at all.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IWorkflowClient.StartAsync{TWorkflow}"/> stores a run in a transaction of its own. When the application
/// saves an order and then starts its workflow, a crash between the two leaves an order without a workflow. A run added
/// here is stored by the application's next save of the same instance: if that save fails, or its transaction rolls
/// back, no run exists.
/// </para>
/// <para>
/// The id of a run must be unique in the store. If a run with the same id is already stored, the save fails with a
/// <see cref="DbUpdateException"/>, and nothing in it commits, the application's data included. This differs from
/// <see cref="IWorkflowClient.StartAsync{TWorkflow}"/>, which returns the existing run: the run and the data commit
/// together or not at all.
/// </para>
/// <para>
/// After a save that adds a run, the workers of every instance look for it at once, when a provider package such as
/// Varig.Npgsql sends notifications and the services created the <see cref="DbContext"/> (<c>AddDbContext</c>,
/// <c>AddDbContextPool</c> or <c>AddDbContextFactory</c>). Inside an explicit transaction, the notification goes out
/// when the transaction commits. Otherwise the workers find the run when they next poll.
/// </para>
/// <para>
/// <see cref="EntityFrameworkCoreVarigBuilderExtensions.UseEntityFrameworkCore{TDbContext}(VarigBuilder)"/> registers it.
/// </para>
/// <para>
/// Varig adds a member to this interface only with a default implementation, so a class of your own that implements it,
/// such as a test double, still compiles after an update.
/// </para>
/// </remarks>
public interface IDbContextWorkflowStarter
{
    /// <summary>Adds a new run of a registered workflow to <paramref name="context"/>, to store with its next save.</summary>
    /// <typeparam name="TWorkflow">The workflow to run. It must be registered with <see cref="VarigBuilder.AddWorkflow{TWorkflow}()"/>.</typeparam>
    /// <param name="context">
    /// The application's <see cref="DbContext"/>, usually the instance that holds the changes the run belongs with. Its
    /// <see cref="DbContext.OnModelCreating"/> calls <see cref="VarigModelBuilderExtensions.ApplyVarig"/>.
    /// </param>
    /// <param name="workflowId">
    /// The run's id, chosen by the caller, such as an order id. It must be unique in the store, and contains no
    /// <c>':'</c>, which Varig keeps for the ids of child workflows.
    /// </param>
    /// <param name="input">The run's input. Its type must be the workflow's <c>TInput</c>.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="workflowId"/> is empty or contains <c>':'</c>, or <paramref name="input"/> is not the workflow's
    /// input type.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="TWorkflow"/> is not registered, <paramref name="context"/> does not map Varig's tables, or
    /// <paramref name="context"/> already tracks a run with the same id.
    /// </exception>
    void AddRun<TWorkflow>(DbContext context, string workflowId, object input)
        where TWorkflow : Workflow;
}
