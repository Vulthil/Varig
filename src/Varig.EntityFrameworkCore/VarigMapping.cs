using Microsoft.EntityFrameworkCore;
using Varig.EntityFrameworkCore.Rows;

namespace Varig.EntityFrameworkCore;

internal static class VarigMapping
{
    public static void EnsureMapped(DbContext context)
    {
        if (context.Model.FindEntityType(typeof(WorkflowRunRow)) is null)
        {
            throw new InvalidOperationException(
                $"'{context.GetType().Name}' does not map Varig's tables. Call modelBuilder.ApplyVarig() in its OnModelCreating.");
        }
    }
}
