using Microsoft.EntityFrameworkCore;
using Varig.EntityFrameworkCore.Rows;

namespace Varig.EntityFrameworkCore;

internal sealed class DbContextWorkflowStarter(IWorkflowRunFactory runFactory, DueRunSaveChangesInterceptor interceptor)
    : IDbContextWorkflowStarter
{
    public void AddRun<TWorkflow>(DbContext context, string workflowId, object input)
        where TWorkflow : Workflow
    {
        ArgumentNullException.ThrowIfNull(context);
        VarigMapping.EnsureMapped(context);
        context.Add(WorkflowRunRow.From(runFactory.CreateRun<TWorkflow>(workflowId, input)));
        interceptor.RecordNewRun(context);
    }
}
