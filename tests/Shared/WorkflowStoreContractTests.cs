using Varig.Storage;

namespace Varig.Shared;

public abstract class WorkflowStoreContractTests : IAsyncLifetime
{
    protected static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    protected static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(1);

    protected CancellationToken CancellationToken { get; } = TestContext.Current.CancellationToken;

    protected IWorkflowStore Store
    {
        get => field ?? throw new InvalidOperationException("InitializeAsync creates the store.");
        private set;
    }

    public async ValueTask InitializeAsync() => Store = await CreateStoreAsync();

    public async ValueTask DisposeAsync()
    {
        await DisposeStoreAsync();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task AStoredRunReadsBackWithEveryValue()
    {
        // Arrange
        var run = NewRun("run-1") with
        {
            WorkflowVersion = 3,
            ParentWorkflowId = "parent-1",
            Status = WorkflowStatus.Failed,
            WakeAt = null,
            FinishedAt = Start.AddMinutes(3),
            Result = """{"value":1}""",
            Error = new WorkflowError("System.TimeoutException", "Timed out."),
        };

        // Act
        await Store.CreateRunAsync(run, CancellationToken);

        // Assert
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldBe(run);
    }

    [Fact]
    public async Task CreatingARunWithAnExistingIdReturnsTheExistingRun()
    {
        // Arrange
        var first = await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);

        // Act
        var second = await Store.CreateRunAsync(NewRun("run-1") with { Input = "other" }, CancellationToken);

        // Assert
        second.ShouldBe(first);
    }

    [Fact]
    public async Task AnUnknownRunIsNull()
    {
        // Act
        var run = await Store.GetRunAsync("run-1", CancellationToken);

        // Assert
        run.ShouldBeNull();
    }

    [Fact]
    public async Task ADueRunIsLeasedToOneInstanceAtATime()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);
        await AcquireAsync("instance-1", Start);

        // Act
        var leased = await AcquireAsync("instance-2", Start);

        // Assert
        leased.ShouldBeEmpty();
    }

    [Fact]
    public async Task ALeasedRunCarriesItsNewLease()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);

        // Act
        var leased = await AcquireAsync("instance-1", Start);

        // Assert
        var lease = leased.ShouldHaveSingleItem().Lease.ShouldNotBeNull();
        lease.WorkflowId.ShouldBe("run-1");
        lease.Owner.ShouldBe("instance-1");
        lease.ExpiresAt.ShouldBe(Start + LeaseDuration);
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull().Lease.ShouldBe(lease);
    }

    [Fact]
    public async Task ALeasedRunKeepsItsWorkflowVersion()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1") with { WorkflowVersion = 2 }, CancellationToken);

        // Act
        var leased = await AcquireAsync("instance-1", Start);

        // Assert
        leased.ShouldHaveSingleItem().WorkflowVersion.ShouldBe(2);
    }

    [Fact]
    public async Task ARunThatIsNotDueYetIsNotLeased()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1") with { WakeAt = Start.AddSeconds(1) }, CancellationToken);

        // Act
        var leased = await AcquireAsync("instance-1", Start);

        // Assert
        leased.ShouldBeEmpty();
    }

    [Fact]
    public async Task LeasingTakesTheEarliestDueRunsUpToTheMaxCount()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-late") with { WakeAt = Start.AddSeconds(-1) }, CancellationToken);
        await Store.CreateRunAsync(NewRun("run-early") with { WakeAt = Start.AddSeconds(-3) }, CancellationToken);
        await Store.CreateRunAsync(NewRun("run-middle") with { WakeAt = Start.AddSeconds(-2) }, CancellationToken);

        // Act
        var leased = await Store.AcquireDueRunsAsync("instance-1", Start, LeaseDuration, maxCount: 2, CancellationToken);

        // Assert
        leased.Select(run => run.Id).ShouldBe(["run-early", "run-middle"]);
    }

    [Fact]
    public async Task AnExpiredLeaseLetsAnotherInstanceTakeTheRun()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);
        await AcquireAsync("instance-1", Start);

        // Act
        var leased = await AcquireAsync("instance-2", Start + LeaseDuration);

        // Assert
        leased.ShouldHaveSingleItem().Lease.ShouldNotBeNull().Owner.ShouldBe("instance-2");
    }

    [Fact]
    public async Task AReleasedLeaseLetsAnotherInstanceTakeTheRunAtOnce()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ReleaseLeaseAsync(lease, CancellationToken);

        // Act
        var leased = await AcquireAsync("instance-2", Start);

        // Assert
        leased.ShouldHaveSingleItem().Lease.ShouldNotBeNull().Owner.ShouldBe("instance-2");
    }

    [Fact]
    public async Task ARenewedLeaseKeepsTheRunFromOtherInstances()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        var renewed = await Store.RenewLeaseAsync(lease, Start + LeaseDuration * 2, CancellationToken);

        // Act
        var leased = await AcquireAsync("instance-2", Start + LeaseDuration);

        // Assert
        renewed.ShouldBe(lease with { ExpiresAt = Start + LeaseDuration * 2 });
        leased.ShouldBeEmpty();
    }

    [Fact]
    public async Task RenewingALeaseThatIsNoLongerCurrentReturnsNull()
    {
        // Arrange
        var oldLease = await CreateLeasedRunAsync("run-1");
        await AcquireAsync("instance-2", Start + LeaseDuration);

        // Act
        var renewed = await Store.RenewLeaseAsync(oldLease, Start + LeaseDuration * 2, CancellationToken);

        // Assert
        renewed.ShouldBeNull();
    }

    [Fact]
    public async Task AWriteWithAnOldLeaseThrowsLeaseLostException()
    {
        // Arrange
        var oldLease = await CreateLeasedRunAsync("run-1");
        await AcquireAsync("instance-2", Start + LeaseDuration);

        // Act
        var act = () => Store.SaveJournalEntryAsync(oldLease, NewEntry("step-1"), CancellationToken);

        // Assert
        await act.ShouldThrowAsync<LeaseLostException>();
        (await Store.GetJournalAsync("run-1", CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task FinishingARunWithAnOldLeaseThrowsLeaseLostException()
    {
        // Arrange
        var oldLease = await CreateLeasedRunAsync("run-1");
        await AcquireAsync("instance-2", Start + LeaseDuration);

        // Act
        var act = () => Store.CompleteRunAsync(oldLease, "1", Start, CancellationToken);

        // Assert
        await act.ShouldThrowAsync<LeaseLostException>();
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull().Status.ShouldBe(WorkflowStatus.Pending);
    }

    [Fact]
    public async Task AJournalEntryReadsBackWithEveryValue()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        var entry = NewEntry("wait-1") with
        {
            Kind = JournalEntryKind.EventWait,
            Status = JournalEntryStatus.Started,
            Attempt = 2,
            DueAt = Start.AddHours(2),
            FinishedAt = Start.AddMinutes(1),
            Result = """{"status":"active"}""",
            EventId = Guid.NewGuid(),
            Error = new WorkflowError("System.InvalidOperationException", "Declined."),
        };

        // Act
        await Store.SaveJournalEntryAsync(lease, entry, CancellationToken);

        // Assert
        (await Store.GetJournalAsync("run-1", CancellationToken)).ShouldHaveSingleItem().ShouldBe(entry);
    }

    [Fact]
    public async Task SavingAnEntryWithAnExistingNameReplacesIt()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.SaveJournalEntryAsync(lease, NewEntry("step-1") with { Status = JournalEntryStatus.Started }, CancellationToken);

        // Act
        await Store.SaveJournalEntryAsync(lease, NewEntry("step-1"), CancellationToken);

        // Assert
        (await Store.GetJournalAsync("run-1", CancellationToken)).ShouldHaveSingleItem().ShouldBe(NewEntry("step-1"));
    }

    [Fact]
    public async Task CompletingARunKeepsItsResultAndEndsItsLease()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");

        // Act
        await Store.CompleteRunAsync(lease, """{"value":1}""", Start.AddMinutes(1), CancellationToken);

        // Assert
        var run = (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull();
        run.ShouldBe(NewRun("run-1") with
        {
            Status = WorkflowStatus.Completed,
            WakeAt = null,
            FinishedAt = Start.AddMinutes(1),
            Result = """{"value":1}""",
        });
        (await AcquireAsync("instance-2", Start.AddDays(1))).ShouldBeEmpty();
    }

    [Fact]
    public async Task FailingARunKeepsItsErrorAndEndsItsLease()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        var error = new WorkflowError("System.InvalidOperationException", "Declined.");

        // Act
        await Store.FailRunAsync(lease, error, Start.AddMinutes(1), CancellationToken);

        // Assert
        var run = (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull();
        run.ShouldBe(NewRun("run-1") with
        {
            Status = WorkflowStatus.Failed,
            WakeAt = null,
            FinishedAt = Start.AddMinutes(1),
            Error = error,
        });
    }

    [Fact]
    public async Task AParkedRunIsDueAtItsWakeTime()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, Start.AddMinutes(5), [], CancellationToken);

        // Act
        var early = await AcquireAsync("instance-1", Start.AddMinutes(5).AddSeconds(-1));
        var due = await AcquireAsync("instance-1", Start.AddMinutes(5));

        // Assert
        early.ShouldBeEmpty();
        due.ShouldHaveSingleItem().Status.ShouldBe(WorkflowStatus.Parked);
    }

    [Fact]
    public async Task PublishingAnEventWakesAParkedRunThatWaitsForIt()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, wakeAt: null, [Wait("key-1")], CancellationToken);

        // Act
        var woken = await Store.PublishEventAsync(NewEvent("key-1", Start.AddMinutes(5)), CancellationToken);

        // Assert
        woken.ShouldBe(1);
        (await AcquireAsync("instance-1", Start.AddMinutes(5))).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ParkingFindsAnEventThatArrivedWhileTheRunExecuted()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddSeconds(1)), CancellationToken);

        // Act
        await Store.ParkRunAsync(lease, Start.AddHours(2), [Wait("key-1")], CancellationToken);

        // Assert
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(Start.AddSeconds(1));
    }

    [Fact]
    public async Task ParkingReplacesTheWaitsOfAnEarlierPark()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, Start, [Wait("key-1")], CancellationToken);
        var newLease = (await AcquireAsync("instance-1", Start)).ShouldHaveSingleItem().Lease.ShouldNotBeNull();
        await Store.ParkRunAsync(newLease, wakeAt: null, [Wait("key-2")], CancellationToken);

        // Act
        var wokenByOldKey = await Store.PublishEventAsync(NewEvent("key-1", Start), CancellationToken);
        var wokenByNewKey = await Store.PublishEventAsync(NewEvent("key-2", Start), CancellationToken);

        // Assert
        wokenByOldKey.ShouldBe(0);
        wokenByNewKey.ShouldBe(1);
    }

    [Fact]
    public async Task AFinishedRunIsNotWokenByAnEvent()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, Start, [Wait("key-1")], CancellationToken);
        var newLease = (await AcquireAsync("instance-1", Start)).ShouldHaveSingleItem().Lease.ShouldNotBeNull();
        await Store.CompleteRunAsync(newLease, "1", Start, CancellationToken);

        // Act
        var woken = await Store.PublishEventAsync(NewEvent("key-1", Start), CancellationToken);

        // Assert
        woken.ShouldBe(0);
    }

    [Fact]
    public async Task FindingAnEventReturnsTheOldestMatchingEvent()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);
        var older = NewEvent("key-1", Start.AddSeconds(1));
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddSeconds(2)), CancellationToken);
        await Store.PublishEventAsync(older, CancellationToken);

        // Act
        var found = await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken);

        // Assert
        found.ShouldBe(older);
    }

    [Fact]
    public async Task AnEventPublishedBeforeTheRunWasCreatedDoesNotMatch()
    {
        // Arrange
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddSeconds(-1)), CancellationToken);
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);

        // Act
        var found = await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken);

        // Assert
        found.ShouldBeNull();
    }

    [Fact]
    public async Task AnEventThatAJournalEntryTookDoesNotMatchAgain()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        var workflowEvent = NewEvent("key-1", Start);
        await Store.PublishEventAsync(workflowEvent, CancellationToken);
        await Store.SaveJournalEntryAsync(lease, NewEntry("wait-1") with { EventId = workflowEvent.Id }, CancellationToken);

        // Act
        var found = await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken);

        // Assert
        found.ShouldBeNull();
    }

    [Fact]
    public async Task PublishingTheSameEventIdAgainHasNoEffect()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, wakeAt: null, [Wait("key-1")], CancellationToken);
        var workflowEvent = NewEvent("key-1", Start);
        await Store.PublishEventAsync(workflowEvent, CancellationToken);

        // Act
        var woken = await Store.PublishEventAsync(workflowEvent, CancellationToken);

        // Assert
        woken.ShouldBe(0);
    }

    [Fact]
    public async Task CompletingAChildRunWakesItsParentThatWaitsForIt()
    {
        // Arrange
        var parentLease = await CreateLeasedRunAsync("parent-1");
        await Store.ParkRunAsync(parentLease, wakeAt: null, [ChildWait("parent-1:child")], CancellationToken);
        var childLease = await CreateLeasedChildRunAsync("parent-1:child", "parent-1");

        // Act
        await Store.CompleteRunAsync(childLease, "1", Start.AddMinutes(1), CancellationToken);

        // Assert
        (await Store.GetRunAsync("parent-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(Start.AddMinutes(1));
        var finished = await Store.FindEventAsync("parent-1", WorkflowEvent.ChildFinishedEventType, "parent-1:child", CancellationToken);
        finished.ShouldNotBeNull().PublishedAt.ShouldBe(Start.AddMinutes(1));
    }

    [Fact]
    public async Task FailingAChildRunWakesItsParentThatWaitsForIt()
    {
        // Arrange
        var parentLease = await CreateLeasedRunAsync("parent-1");
        await Store.ParkRunAsync(parentLease, wakeAt: null, [ChildWait("parent-1:child")], CancellationToken);
        var childLease = await CreateLeasedChildRunAsync("parent-1:child", "parent-1");

        // Act
        await Store.FailRunAsync(childLease, new WorkflowError("System.InvalidOperationException", "Declined."), Start.AddMinutes(1), CancellationToken);

        // Assert
        (await Store.GetRunAsync("parent-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(Start.AddMinutes(1));
    }

    [Fact]
    public async Task ParkingFindsAChildThatFinishedWhileItsParentExecuted()
    {
        // Arrange
        var parentLease = await CreateLeasedRunAsync("parent-1");
        var childLease = await CreateLeasedChildRunAsync("parent-1:child", "parent-1");
        await Store.CompleteRunAsync(childLease, "1", Start.AddMinutes(1), CancellationToken);

        // Act
        await Store.ParkRunAsync(parentLease, wakeAt: null, [ChildWait("parent-1:child")], CancellationToken);

        // Assert
        (await Store.GetRunAsync("parent-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(Start.AddMinutes(1));
    }

    [Fact]
    public async Task FinishingARunWithoutAParentPublishesNoEvent()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("observer-1") with { WakeAt = Start.AddDays(1) }, CancellationToken);
        var lease = await CreateLeasedRunAsync("run-1");

        // Act
        await Store.CompleteRunAsync(lease, "1", Start.AddMinutes(1), CancellationToken);

        // Assert
        (await Store.FindEventAsync("observer-1", WorkflowEvent.ChildFinishedEventType, "run-1", CancellationToken)).ShouldBeNull();
    }

    protected static WorkflowRun NewRun(string id) => new()
    {
        Id = id,
        WorkflowName = "Workflow",
        Input = "{}",
        Status = WorkflowStatus.Pending,
        CreatedAt = Start,
        WakeAt = Start,
    };

    protected static JournalEntry NewEntry(string name) => new()
    {
        Name = name,
        Kind = JournalEntryKind.Step,
        Status = JournalEntryStatus.Completed,
        StartedAt = Start,
        Attempt = 1,
        FinishedAt = Start,
    };

    protected static EventWait Wait(string correlationKey) => new("wait-1", "Confirmed", correlationKey);

    protected static EventWait ChildWait(string childWorkflowId) =>
        new("child", WorkflowEvent.ChildFinishedEventType, childWorkflowId);

    protected static WorkflowEvent NewEvent(string correlationKey, DateTimeOffset publishedAt) =>
        new(Guid.NewGuid(), "Confirmed", correlationKey, "{}", publishedAt);

    protected abstract ValueTask<IWorkflowStore> CreateStoreAsync();

    protected virtual ValueTask DisposeStoreAsync() => ValueTask.CompletedTask;

    protected Task<IReadOnlyList<WorkflowRun>> AcquireAsync(string owner, DateTimeOffset now) =>
        Store.AcquireDueRunsAsync(owner, now, LeaseDuration, maxCount: 10, CancellationToken);

    protected async Task<WorkflowLease> CreateLeasedRunAsync(string id)
    {
        await Store.CreateRunAsync(NewRun(id), CancellationToken);
        return (await AcquireAsync("instance-1", Start)).Single().Lease!;
    }

    protected async Task<WorkflowLease> CreateLeasedChildRunAsync(string id, string parentWorkflowId)
    {
        await Store.CreateRunAsync(NewRun(id) with { ParentWorkflowId = parentWorkflowId }, CancellationToken);
        return (await AcquireAsync("instance-1", Start)).Single(run => run.Id == id).Lease!;
    }
}
