using Varig.Storage;

namespace Varig.Testing.Tests;

public sealed class InMemoryWorkflowStoreTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(1);

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly InMemoryWorkflowStore _store = new();

    [Fact]
    public async Task CreatingARunWithAnExistingIdReturnsTheExistingRun()
    {
        // Arrange
        var first = await _store.CreateRunAsync(NewRun("run-1"), _cancellationToken);

        // Act
        var second = await _store.CreateRunAsync(NewRun("run-1") with { Input = "other" }, _cancellationToken);

        // Assert
        second.ShouldBe(first);
    }

    [Fact]
    public async Task ADueRunIsLeasedToOneInstanceAtATime()
    {
        // Arrange
        await _store.CreateRunAsync(NewRun("run-1"), _cancellationToken);
        await AcquireAsync("instance-1", Start);

        // Act
        var leased = await AcquireAsync("instance-2", Start);

        // Assert
        leased.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnExpiredLeaseLetsAnotherInstanceTakeTheRun()
    {
        // Arrange
        await _store.CreateRunAsync(NewRun("run-1"), _cancellationToken);
        await AcquireAsync("instance-1", Start);

        // Act
        var leased = await AcquireAsync("instance-2", Start + LeaseDuration);

        // Assert
        leased.ShouldHaveSingleItem().Lease.ShouldNotBeNull().Owner.ShouldBe("instance-2");
    }

    [Fact]
    public async Task AWriteWithAnOldLeaseThrowsLeaseLostException()
    {
        // Arrange
        await _store.CreateRunAsync(NewRun("run-1"), _cancellationToken);
        var oldLease = (await AcquireAsync("instance-1", Start)).Single().Lease!;
        await AcquireAsync("instance-2", Start + LeaseDuration);

        // Act
        var act = () => _store.SaveJournalEntryAsync(oldLease, NewEntry("step-1"), _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<LeaseLostException>();
        (await _store.GetJournalAsync("run-1", _cancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task PublishingAnEventWakesAParkedRunThatWaitsForIt()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await _store.ParkRunAsync(lease, wakeAt: null, [Wait("key-1")], _cancellationToken);

        // Act
        var woken = await _store.PublishEventAsync(NewEvent("key-1", Start.AddMinutes(5)), _cancellationToken);

        // Assert
        woken.ShouldBe(1);
        (await AcquireAsync("instance-1", Start.AddMinutes(5))).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ParkingFindsAnEventThatArrivedWhileTheRunExecuted()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await _store.PublishEventAsync(NewEvent("key-1", Start.AddSeconds(1)), _cancellationToken);

        // Act
        await _store.ParkRunAsync(lease, Start.AddHours(2), [Wait("key-1")], _cancellationToken);

        // Assert
        (await _store.GetRunAsync("run-1", _cancellationToken))!.WakeAt.ShouldBe(Start.AddSeconds(1));
    }

    [Fact]
    public async Task AnEventPublishedBeforeTheRunWasCreatedDoesNotMatch()
    {
        // Arrange
        await _store.PublishEventAsync(NewEvent("key-1", Start.AddSeconds(-1)), _cancellationToken);
        await _store.CreateRunAsync(NewRun("run-1"), _cancellationToken);

        // Act
        var found = await _store.FindEventAsync("run-1", "Confirmed", "key-1", _cancellationToken);

        // Assert
        found.ShouldBeNull();
    }

    [Fact]
    public async Task AnEventThatAJournalEntryTookDoesNotMatchAgain()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        var workflowEvent = NewEvent("key-1", Start);
        await _store.PublishEventAsync(workflowEvent, _cancellationToken);
        await _store.SaveJournalEntryAsync(lease, NewEntry("wait-1") with { EventId = workflowEvent.Id }, _cancellationToken);

        // Act
        var found = await _store.FindEventAsync("run-1", "Confirmed", "key-1", _cancellationToken);

        // Assert
        found.ShouldBeNull();
    }

    [Fact]
    public async Task PublishingTheSameEventIdAgainHasNoEffect()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await _store.ParkRunAsync(lease, wakeAt: null, [Wait("key-1")], _cancellationToken);
        var workflowEvent = NewEvent("key-1", Start);
        await _store.PublishEventAsync(workflowEvent, _cancellationToken);

        // Act
        var woken = await _store.PublishEventAsync(workflowEvent, _cancellationToken);

        // Assert
        woken.ShouldBe(0);
    }

    [Fact]
    public async Task ACrashBeforeSaveLeavesTheJournalUnchanged()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        _store.SimulateCrash("step-1", CrashPoint.BeforeSave);

        // Act
        var act = () => _store.SaveJournalEntryAsync(lease, NewEntry("step-1"), _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<SimulatedCrashException>();
        (await _store.GetJournalAsync("run-1", _cancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ACrashAfterSaveKeepsTheEntry()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        _store.SimulateCrash("step-1", CrashPoint.AfterSave);

        // Act
        var act = () => _store.SaveJournalEntryAsync(lease, NewEntry("step-1"), _cancellationToken);

        // Assert
        await act.ShouldThrowAsync<SimulatedCrashException>();
        (await _store.GetJournalAsync("run-1", _cancellationToken)).ShouldHaveSingleItem().Name.ShouldBe("step-1");
    }

    [Fact]
    public async Task ASimulatedCrashHappensOnce()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        _store.SimulateCrash("step-1", CrashPoint.BeforeSave);
        await Should.ThrowAsync<SimulatedCrashException>(
            () => _store.SaveJournalEntryAsync(lease, NewEntry("step-1"), _cancellationToken));

        // Act
        await _store.SaveJournalEntryAsync(lease, NewEntry("step-1"), _cancellationToken);

        // Assert
        (await _store.GetJournalAsync("run-1", _cancellationToken)).ShouldHaveSingleItem();
    }

    private static WorkflowRun NewRun(string id) => new()
    {
        Id = id,
        WorkflowName = "Workflow",
        Input = "{}",
        Status = WorkflowStatus.Pending,
        CreatedAt = Start,
        WakeAt = Start,
    };

    private static JournalEntry NewEntry(string name) => new()
    {
        Name = name,
        Kind = JournalEntryKind.Step,
        Status = JournalEntryStatus.Completed,
        StartedAt = Start,
        Attempt = 1,
        FinishedAt = Start,
    };

    private static EventWait Wait(string correlationKey) => new("wait-1", "Confirmed", correlationKey);

    private static WorkflowEvent NewEvent(string correlationKey, DateTimeOffset publishedAt) =>
        new(Guid.NewGuid(), "Confirmed", correlationKey, "{}", publishedAt);

    private Task<IReadOnlyList<WorkflowRun>> AcquireAsync(string owner, DateTimeOffset now) =>
        _store.AcquireDueRunsAsync(owner, now, LeaseDuration, maxCount: 10, _cancellationToken);

    private async Task<WorkflowLease> CreateLeasedRunAsync(string id)
    {
        await _store.CreateRunAsync(NewRun(id), _cancellationToken);
        return (await AcquireAsync("instance-1", Start)).Single().Lease!;
    }
}
