using Varig.Storage;

namespace Varig.Tests.Runtime.Fixtures;

// Saves a message as a run on another instance would, so no run on this instance executes and no signal fires.
internal static class StoredMessages
{
    public static async Task SaveAsync(IWorkflowStore store, DateTimeOffset now, string messageName, string payload)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await store.CreateRunAsync(
            new WorkflowRun
            {
                Id = "signup-9",
                WorkflowName = "SignupWorkflow",
                Input = "{}",
                Status = WorkflowStatus.Pending,
                CreatedAt = now,
                WakeAt = now,
            },
            cancellationToken);
        var leased = await store.AcquireDueRunsAsync("other-instance", now, TimeSpan.FromHours(1), 1, cancellationToken);
        await store.SaveMessageAsync(
            leased.Single().Lease!,
            new JournalEntry
            {
                Name = "welcome",
                Kind = JournalEntryKind.Message,
                Status = JournalEntryStatus.Completed,
                StartedAt = now,
                FinishedAt = now,
            },
            new OutboxMessage
            {
                Id = "signup-9:welcome",
                WorkflowId = "signup-9",
                MessageName = messageName,
                Payload = payload,
                CreatedAt = now,
                DueAt = now,
            },
            cancellationToken);
    }
}
