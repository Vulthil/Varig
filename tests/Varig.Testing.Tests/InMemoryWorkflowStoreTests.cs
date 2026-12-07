using Varig.Shared;
using Varig.Storage;

namespace Varig.Testing.Tests;

public sealed class InMemoryWorkflowStoreTests : WorkflowStoreContractTests
{
    private readonly InMemoryWorkflowStore _memoryStore = new();

    [Fact]
    public async Task ACrashBeforeSaveLeavesTheJournalUnchanged()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        _memoryStore.SimulateCrash("step-1", CrashPoint.BeforeSave);

        // Act
        var act = () => Store.SaveJournalEntryAsync(lease, NewEntry("step-1"), CancellationToken);

        // Assert
        await act.ShouldThrowAsync<SimulatedCrashException>();
        (await Store.GetJournalAsync("run-1", CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ACrashAfterSaveKeepsTheEntry()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        _memoryStore.SimulateCrash("step-1", CrashPoint.AfterSave);

        // Act
        var act = () => Store.SaveJournalEntryAsync(lease, NewEntry("step-1"), CancellationToken);

        // Assert
        await act.ShouldThrowAsync<SimulatedCrashException>();
        (await Store.GetJournalAsync("run-1", CancellationToken)).ShouldHaveSingleItem().Name.ShouldBe("step-1");
    }

    [Fact]
    public async Task ASimulatedCrashHappensOnce()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        _memoryStore.SimulateCrash("step-1", CrashPoint.BeforeSave);
        await Should.ThrowAsync<SimulatedCrashException>(
            () => Store.SaveJournalEntryAsync(lease, NewEntry("step-1"), CancellationToken));

        // Act
        await Store.SaveJournalEntryAsync(lease, NewEntry("step-1"), CancellationToken);

        // Assert
        (await Store.GetJournalAsync("run-1", CancellationToken)).ShouldHaveSingleItem();
    }

    protected override ValueTask<IWorkflowStore> CreateStoreAsync() => ValueTask.FromResult<IWorkflowStore>(_memoryStore);
}
