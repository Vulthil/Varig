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
            CancelRequestedAt = Start.AddMinutes(2),
            CancelReason = "The customer canceled the order.",
            Result = """{"value":1}""",
            Error = new WorkflowError
            {
                Type = "System.TimeoutException",
                Message = "Timed out.",
                StackTrace = "   at Shop.Payments.ChargeAsync()",
            },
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
            Error = new WorkflowError
            {
                Type = "System.InvalidOperationException",
                Message = "Declined.",
                StackTrace = "   at Shop.Payments.ChargeAsync()",
            },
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
        var error = new WorkflowError
        {
            Type = "System.InvalidOperationException",
            Message = "Declined.",
            StackTrace = "   at Shop.Payments.ChargeAsync()",
        };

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
        await Store.ParkRunAsync(lease, Start.AddMinutes(5), [], wakeOnCancel: true, CancellationToken);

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
        await Store.ParkRunAsync(lease, wakeAt: null, [Wait("key-1")], wakeOnCancel: true, CancellationToken);

        // Act
        var woken = await Store.PublishEventAsync(NewEvent("key-1", Start.AddMinutes(5)), CancellationToken);

        // Assert
        woken.ShouldBe(1);
        (await AcquireAsync("instance-1", Start.AddMinutes(5))).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ParkingFindsAnEventFromASlowerClockThatArrivedWhileTheRunExecuted()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        var workflowEvent = NewEvent("key-1", Start.AddSeconds(-1));
        await Store.PublishEventAsync(workflowEvent, CancellationToken);

        // Act
        await Store.ParkRunAsync(lease, wakeAt: null, [Wait("key-1")], wakeOnCancel: true, CancellationToken);

        // Assert
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(workflowEvent.PublishedAt);
        (await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken)).ShouldBe(workflowEvent);
    }

    [Fact]
    public async Task ARunThatIsStoredLaterThanItWasCreatedFindsAnEventFromInBetween()
    {
        // Arrange
        var workflowEvent = NewEvent("key-1", Start.AddSeconds(1));
        await Store.PublishEventAsync(workflowEvent, CancellationToken);

        // Act
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);

        // Assert
        (await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken)).ShouldBe(workflowEvent);
    }

    [Fact]
    public async Task ARunDoesNotFindAnOlderEventFromBeforeItWasStored()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddSeconds(-1)), CancellationToken);

        // Act
        await Store.CreateRunAsync(NewRun("run-2"), CancellationToken);

        // Assert
        (await Store.FindEventAsync("run-2", "Confirmed", "key-1", CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task AnEventFromASlowerClockReachesARunThatAlreadyWaitsForIt()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, wakeAt: null, [Wait("key-1")], wakeOnCancel: true, CancellationToken);
        var workflowEvent = NewEvent("key-1", Start.AddSeconds(-1));

        // Act
        var woken = await Store.PublishEventAsync(workflowEvent, CancellationToken);

        // Assert
        woken.ShouldBe(1);
        (await AcquireAsync("instance-1", Start)).ShouldHaveSingleItem();
        var found = await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken);
        found.ShouldNotBeNull().Id.ShouldBe(workflowEvent.Id);
    }

    [Fact]
    public async Task ParkingFindsAnEventThatArrivedWhileTheRunExecuted()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddSeconds(1)), CancellationToken);

        // Act
        await Store.ParkRunAsync(lease, Start.AddHours(2), [Wait("key-1")], wakeOnCancel: true, CancellationToken);

        // Assert
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(Start.AddSeconds(1));
    }

    [Fact]
    public async Task ParkingReplacesTheWaitsOfAnEarlierPark()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, Start, [Wait("key-1")], wakeOnCancel: true, CancellationToken);
        var newLease = (await AcquireAsync("instance-1", Start)).ShouldHaveSingleItem().Lease.ShouldNotBeNull();
        await Store.ParkRunAsync(newLease, wakeAt: null, [Wait("key-2")], wakeOnCancel: true, CancellationToken);

        // Act
        var wokenByOldKey = await Store.PublishEventAsync(NewEvent("key-1", Start), CancellationToken);
        var wokenByNewKey = await Store.PublishEventAsync(NewEvent("key-2", Start), CancellationToken);

        // Assert
        wokenByOldKey.ShouldBe(0);
        wokenByNewKey.ShouldBe(1);
    }

    [Theory]
    [InlineData("Received")]
    [InlineData("Refused")]
    public async Task AnyOfItsEventsWakesARunThatWaitsForSeveral(string eventName)
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, wakeAt: null, ReceivedOrRefused("key-1"), wakeOnCancel: true, CancellationToken);

        // Act
        var woken = await Store.PublishEventAsync(NewEvent("key-1", Start) with { EventName = eventName }, CancellationToken);

        // Assert
        woken.ShouldBe(1);
        (await AcquireAsync("instance-1", Start)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ARunWhoseWaitsAllMatchOneEventIsWokenOnce()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        EventWait[] waits = [Wait("key-1") with { Name = "wait:0" }, Wait("key-1") with { Name = "wait:1" }];
        await Store.ParkRunAsync(lease, wakeAt: null, waits, wakeOnCancel: true, CancellationToken);

        // Act
        var woken = await Store.PublishEventAsync(NewEvent("key-1", Start), CancellationToken);

        // Assert
        woken.ShouldBe(1);
    }

    [Theory]
    [InlineData("Received", "Refused")]
    [InlineData("Refused", "Received")]
    public async Task ParkingWithSeveralWaitsIsDueAtTheTimeOfTheOldestStoredEvent(string oldest, string newest)
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddSeconds(2)) with { EventName = newest }, CancellationToken);
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddSeconds(1)) with { EventName = oldest }, CancellationToken);

        // Act
        await Store.ParkRunAsync(lease, Start.AddHours(2), ReceivedOrRefused("key-1"), wakeOnCancel: true, CancellationToken);

        // Assert
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(Start.AddSeconds(1));
    }

    [Fact]
    public async Task AFinishedRunIsNotWokenByAnEvent()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, Start, [Wait("key-1")], wakeOnCancel: true, CancellationToken);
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
        await Store.ParkRunAsync(lease, wakeAt: null, [Wait("key-1")], wakeOnCancel: true, CancellationToken);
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
        await Store.ParkRunAsync(parentLease, wakeAt: null, [ChildWait("parent-1:child")], wakeOnCancel: true, CancellationToken);
        var childLease = await CreateLeasedChildRunAsync("parent-1:child", "parent-1");

        // Act
        await Store.CompleteRunAsync(childLease, "1", Start.AddMinutes(1), CancellationToken);

        // Assert
        (await Store.GetRunAsync("parent-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(Start.AddMinutes(1));
        var finished = await Store.FindEventAsync("parent-1", WorkflowEvent.ChildFinishedEventName, "parent-1:child", CancellationToken);
        finished.ShouldNotBeNull().PublishedAt.ShouldBe(Start.AddMinutes(1));
    }

    [Fact]
    public async Task AChildThatFinishesOnASlowerClockWakesItsParentThatWaitsForIt()
    {
        // Arrange
        var parentLease = await CreateLeasedRunAsync("parent-1");
        await Store.ParkRunAsync(parentLease, wakeAt: null, [ChildWait("parent-1:child")], wakeOnCancel: true, CancellationToken);
        var childLease = await CreateLeasedChildRunAsync("parent-1:child", "parent-1");

        // Act
        await Store.CompleteRunAsync(childLease, "1", Start.AddSeconds(-1), CancellationToken);

        // Assert
        (await AcquireAsync("instance-1", Start)).ShouldHaveSingleItem().Id.ShouldBe("parent-1");
        (await Store.FindEventAsync("parent-1", WorkflowEvent.ChildFinishedEventName, "parent-1:child", CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task ParkingFindsAChildThatFinishedOnASlowerClockWhileItsParentExecuted()
    {
        // Arrange
        var parentLease = await CreateLeasedRunAsync("parent-1");
        var childLease = await CreateLeasedChildRunAsync("parent-1:child", "parent-1");
        await Store.CompleteRunAsync(childLease, "1", Start.AddSeconds(-1), CancellationToken);

        // Act
        await Store.ParkRunAsync(parentLease, wakeAt: null, [ChildWait("parent-1:child")], wakeOnCancel: true, CancellationToken);

        // Assert
        (await AcquireAsync("instance-1", Start)).ShouldHaveSingleItem().Id.ShouldBe("parent-1");
    }

    [Fact]
    public async Task FailingAChildRunWakesItsParentThatWaitsForIt()
    {
        // Arrange
        var parentLease = await CreateLeasedRunAsync("parent-1");
        await Store.ParkRunAsync(parentLease, wakeAt: null, [ChildWait("parent-1:child")], wakeOnCancel: true, CancellationToken);
        var childLease = await CreateLeasedChildRunAsync("parent-1:child", "parent-1");

        // Act
        await Store.FailRunAsync(childLease, new WorkflowError
        {
            Type = "System.InvalidOperationException",
            Message = "Declined.",
        }, Start.AddMinutes(1), CancellationToken);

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
        await Store.ParkRunAsync(parentLease, wakeAt: null, [ChildWait("parent-1:child")], wakeOnCancel: true, CancellationToken);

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
        (await Store.FindEventAsync("observer-1", WorkflowEvent.ChildFinishedEventName, "run-1", CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task AnOutboxMessageReadsBackWithEveryValue()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        var message = NewMessage("run-1:welcome", Start) with
        {
            Payload = """{"email":"ada@example.com"}""",
            CreatedAt = Start.AddSeconds(-1),
            TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
            TraceState = "vendor=value",
        };
        await SaveMessageAsync(lease, message);

        // Act
        var acquired = (await AcquireMessagesAsync("instance-1", Start)).ShouldHaveSingleItem();

        // Assert
        acquired.ShouldBe(message with
        {
            Lease = new MessageLease
            {
                MessageId = "run-1:welcome",
                Id = acquired.Lease.ShouldNotBeNull().Id,
                Owner = "instance-1",
                ExpiresAt = Start + LeaseDuration,
            },
        });
    }

    [Fact]
    public async Task SavingAMessageSavesItsJournalEntry()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        var entry = NewEntry("welcome") with { Kind = JournalEntryKind.Message, Attempt = 0 };

        // Act
        await Store.SaveMessageAsync(lease, entry, NewMessage("run-1:welcome", Start), CancellationToken);

        // Assert
        (await Store.GetJournalAsync("run-1", CancellationToken)).ShouldHaveSingleItem().ShouldBe(entry);
    }

    [Fact]
    public async Task SavingAMessageWithAnOldLeaseThrowsLeaseLostExceptionAndSavesNothing()
    {
        // Arrange
        var oldLease = await CreateLeasedRunAsync("run-1");
        await AcquireAsync("instance-2", Start + LeaseDuration);

        // Act
        var act = () => SaveMessageAsync(oldLease, NewMessage("run-1:welcome", Start));

        // Assert
        await act.ShouldThrowAsync<LeaseLostException>();
        (await Store.GetJournalAsync("run-1", CancellationToken)).ShouldBeEmpty();
        (await AcquireMessagesAsync("instance-1", Start + LeaseDuration)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ADueMessageIsLeasedToOneRelayAtATime()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await SaveMessageAsync(lease, NewMessage("run-1:welcome", Start));
        await AcquireMessagesAsync("instance-1", Start);

        // Act
        var acquired = await AcquireMessagesAsync("instance-2", Start.AddSeconds(30));

        // Assert
        acquired.ShouldBeEmpty();
    }

    [Fact]
    public async Task AMessageThatIsNotDueYetIsNotLeased()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await SaveMessageAsync(lease, NewMessage("run-1:welcome", Start.AddMinutes(1)));

        // Act
        var acquired = await AcquireMessagesAsync("instance-1", Start.AddSeconds(59));

        // Assert
        acquired.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnExpiredMessageLeaseLetsAnotherRelayTakeTheMessage()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await SaveMessageAsync(lease, NewMessage("run-1:welcome", Start));
        await AcquireMessagesAsync("instance-1", Start);

        // Act
        var acquired = await AcquireMessagesAsync("instance-2", Start + LeaseDuration);

        // Assert
        acquired.ShouldHaveSingleItem().Lease.ShouldNotBeNull().Owner.ShouldBe("instance-2");
    }

    [Fact]
    public async Task ACompletedMessageIsNotLeasedAgain()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await SaveMessageAsync(lease, NewMessage("run-1:welcome", Start));
        var acquired = (await AcquireMessagesAsync("instance-1", Start)).Single();

        // Act
        await Store.CompleteMessageAsync(acquired.Lease!, CancellationToken);

        // Assert
        (await AcquireMessagesAsync("instance-2", Start + LeaseDuration)).ShouldBeEmpty();
    }

    [Fact]
    public async Task RetryingAMessageCountsTheAttemptAndKeepsTheError()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await SaveMessageAsync(lease, NewMessage("run-1:welcome", Start));
        var acquired = (await AcquireMessagesAsync("instance-1", Start)).Single();

        // Act
        await Store.RetryMessageAsync(acquired.Lease!, Start.AddSeconds(2), "System.TimeoutException: The broker is down.", CancellationToken);

        // Assert
        var retried = (await AcquireMessagesAsync("instance-1", Start.AddSeconds(2))).ShouldHaveSingleItem();
        retried.Attempts.ShouldBe(1);
        retried.LastError.ShouldBe("System.TimeoutException: The broker is down.");
        retried.DueAt.ShouldBe(Start.AddSeconds(2));
    }

    [Fact]
    public async Task ARetriedMessageIsNotDueBeforeItsNewDueTime()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await SaveMessageAsync(lease, NewMessage("run-1:welcome", Start));
        var acquired = (await AcquireMessagesAsync("instance-1", Start)).Single();

        // Act
        await Store.RetryMessageAsync(acquired.Lease!, Start.AddSeconds(2), "error", CancellationToken);

        // Assert
        (await AcquireMessagesAsync("instance-1", Start.AddSeconds(1))).ShouldBeEmpty();
    }

    [Fact]
    public async Task RetryingAMessageWithAnOldLeaseChangesNothing()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await SaveMessageAsync(lease, NewMessage("run-1:welcome", Start));
        var oldLease = (await AcquireMessagesAsync("instance-1", Start)).Single().Lease!;
        await AcquireMessagesAsync("instance-2", Start + LeaseDuration);

        // Act
        await Store.RetryMessageAsync(oldLease, Start, "error", CancellationToken);

        // Assert
        (await AcquireMessagesAsync("instance-3", Start + LeaseDuration + TimeSpan.FromSeconds(1))).ShouldBeEmpty();
    }

    [Fact]
    public async Task LeasingTakesTheEarliestDueMessagesUpToTheMaxCount()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await SaveMessageAsync(lease, NewMessage("run-1:third", Start.AddSeconds(2)));
        await SaveMessageAsync(lease, NewMessage("run-1:first", Start));
        await SaveMessageAsync(lease, NewMessage("run-1:second", Start.AddSeconds(1)));

        // Act
        var acquired = await AcquireMessagesAsync("instance-1", Start.AddSeconds(2), maxCount: 2);

        // Assert
        acquired.Select(message => message.Id).ShouldBe(["run-1:first", "run-1:second"]);
    }

    [Fact]
    public async Task SavingAMessageWithAnExistingIdKeepsTheFirstMessage()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await SaveMessageAsync(lease, NewMessage("run-1:welcome", Start) with { Payload = """{"attempt":1}""" });

        // Act
        await SaveMessageAsync(lease, NewMessage("run-1:welcome", Start) with { Payload = """{"attempt":2}""" });

        // Assert
        (await AcquireMessagesAsync("instance-1", Start)).ShouldHaveSingleItem().Payload.ShouldBe("""{"attempt":1}""");
    }

    [Fact]
    public async Task ACancelRequestForAnUnknownRunReturnsFalse()
    {
        // Act
        var requested = await Store.RequestCancelAsync("run-1", "Too late.", Start, CancellationToken);

        // Assert
        requested.ShouldBeFalse();
    }

    [Fact]
    public async Task ACancelRequestForAFinishedRunReturnsFalseAndChangesNothing()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.CompleteRunAsync(lease, "1", Start.AddMinutes(1), CancellationToken);
        var completed = await Store.GetRunAsync("run-1", CancellationToken);

        // Act
        var requested = await Store.RequestCancelAsync("run-1", "Too late.", Start.AddMinutes(2), CancellationToken);

        // Assert
        requested.ShouldBeFalse();
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldBe(completed);
    }

    [Fact]
    public async Task ACancelRequestKeepsItsTimeAndReasonAndMakesAParkedRunDueAtOnce()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, Start.AddDays(1), [Wait("key-1")], wakeOnCancel: true, CancellationToken);

        // Act
        var requested = await Store.RequestCancelAsync("run-1", "The customer canceled.", Start.AddMinutes(5), CancellationToken);

        // Assert
        requested.ShouldBeTrue();
        var run = (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull();
        run.CancelRequestedAt.ShouldBe(Start.AddMinutes(5));
        run.CancelReason.ShouldBe("The customer canceled.");
        (await AcquireAsync("instance-1", Start.AddMinutes(5))).ShouldHaveSingleItem().Id.ShouldBe("run-1");
    }

    [Fact]
    public async Task ACancelRequestDoesNotMakeARunDueLaterThanItsWakeTime()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);

        // Act
        await Store.RequestCancelAsync("run-1", reason: null, Start.AddMinutes(5), CancellationToken);

        // Assert
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(Start);
    }

    [Fact]
    public async Task ASecondCancelRequestReturnsTrueButKeepsTheFirstTimeAndReason()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ParkRunAsync(lease, Start.AddDays(1), [], wakeOnCancel: true, CancellationToken);
        await Store.RequestCancelAsync("run-1", "First.", Start.AddMinutes(5), CancellationToken);

        // Act
        var requested = await Store.RequestCancelAsync("run-1", "Second.", Start.AddMinutes(1), CancellationToken);

        // Assert
        requested.ShouldBeTrue();
        var run = (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull();
        run.CancelRequestedAt.ShouldBe(Start.AddMinutes(5));
        run.CancelReason.ShouldBe("First.");
        run.WakeAt.ShouldBe(Start.AddMinutes(5));
    }

    [Fact]
    public async Task ACancelRequestReachesTheUnfinishedChildrenOfTheRunAndTheirChildren()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("parent-1") with { WakeAt = Start.AddDays(1) }, CancellationToken);
        await Store.CreateRunAsync(NewRun("parent-1:child") with { ParentWorkflowId = "parent-1", WakeAt = null }, CancellationToken);
        await Store.CreateRunAsync(
            NewRun("parent-1:child:grandchild") with { ParentWorkflowId = "parent-1:child", WakeAt = Start.AddDays(1) },
            CancellationToken);
        await Store.CreateRunAsync(NewRun("parent-2") with { WakeAt = Start.AddDays(1) }, CancellationToken);
        await Store.CreateRunAsync(NewRun("parent-2:child") with { ParentWorkflowId = "parent-2", WakeAt = Start.AddDays(1) }, CancellationToken);

        // Act
        await Store.RequestCancelAsync("parent-1", "The order was canceled.", Start.AddMinutes(5), CancellationToken);

        // Assert
        foreach (var id in new[] { "parent-1", "parent-1:child", "parent-1:child:grandchild" })
        {
            var run = (await Store.GetRunAsync(id, CancellationToken)).ShouldNotBeNull();
            run.CancelRequestedAt.ShouldBe(Start.AddMinutes(5));
            run.CancelReason.ShouldBe("The order was canceled.");
            run.WakeAt.ShouldBe(Start.AddMinutes(5));
        }

        (await Store.GetRunAsync("parent-2:child", CancellationToken)).ShouldNotBeNull().CancelRequestedAt.ShouldBeNull();
    }

    [Fact]
    public async Task ACancelRequestLeavesAFinishedChildAndAChildWithItsOwnRequestAsTheyAre()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("parent-1") with { WakeAt = Start.AddDays(1) }, CancellationToken);
        var finishedLease = await CreateLeasedChildRunAsync("parent-1:finished", "parent-1");
        await Store.CompleteRunAsync(finishedLease, "1", Start, CancellationToken);
        await Store.CreateRunAsync(
            NewRun("parent-1:canceled") with { ParentWorkflowId = "parent-1", WakeAt = Start.AddDays(1) },
            CancellationToken);
        await Store.RequestCancelAsync("parent-1:canceled", "Its own reason.", Start.AddMinutes(1), CancellationToken);
        await Store.CreateRunAsync(
            NewRun("parent-1:canceled:cleanup") with { ParentWorkflowId = "parent-1:canceled", WakeAt = Start.AddDays(1) },
            CancellationToken);
        var finished = await Store.GetRunAsync("parent-1:finished", CancellationToken);

        // Act
        await Store.RequestCancelAsync("parent-1", "The order was canceled.", Start.AddMinutes(5), CancellationToken);

        // Assert
        (await Store.GetRunAsync("parent-1:finished", CancellationToken)).ShouldBe(finished);
        var canceled = (await Store.GetRunAsync("parent-1:canceled", CancellationToken)).ShouldNotBeNull();
        canceled.CancelRequestedAt.ShouldBe(Start.AddMinutes(1));
        canceled.CancelReason.ShouldBe("Its own reason.");
        (await Store.GetRunAsync("parent-1:canceled:cleanup", CancellationToken)).ShouldNotBeNull().CancelRequestedAt.ShouldBeNull();
    }

    [Fact]
    public async Task AParkThatWakesOnCancelMakesARunWithACancelRequestDueAtOnce()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.RequestCancelAsync("run-1", reason: null, Start.AddMinutes(1), CancellationToken);

        // Act
        await Store.ParkRunAsync(lease, Start.AddDays(1), [Wait("key-1")], wakeOnCancel: true, CancellationToken);

        // Assert
        var run = (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull();
        run.Status.ShouldBe(WorkflowStatus.Parked);
        run.WakeAt.ShouldBe(Start.AddMinutes(1));
    }

    [Fact]
    public async Task AParkThatDoesNotWakeOnCancelKeepsItsWakeTime()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.RequestCancelAsync("run-1", reason: null, Start.AddMinutes(1), CancellationToken);

        // Act
        await Store.ParkRunAsync(lease, Start.AddDays(1), [], wakeOnCancel: false, CancellationToken);

        // Assert
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(Start.AddDays(1));
    }

    [Fact]
    public async Task ACanceledRunKeepsItsErrorAndHasNoWakeTimeOrLease()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        var error = new WorkflowError
        {
            Type = "Varig.WorkflowCanceledException",
            Message = "Workflow run 'run-1' was canceled.",
            StackTrace = "   at Shop.Orders.RunAsync()",
        };

        // Act
        await Store.CancelRunAsync(lease, error, Start.AddMinutes(2), CancellationToken);

        // Assert
        var run = (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull();
        run.Status.ShouldBe(WorkflowStatus.Canceled);
        run.Error.ShouldBe(error);
        run.FinishedAt.ShouldBe(Start.AddMinutes(2));
        run.WakeAt.ShouldBeNull();
        run.Lease.ShouldBeNull();
        (await AcquireAsync("instance-2", Start.AddDays(1))).ShouldBeEmpty();
    }

    [Fact]
    public async Task CancelingARunUnderALeaseThatIsNoLongerCurrentThrowsAndChangesNothing()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("run-1");
        await Store.ReleaseLeaseAsync(lease, CancellationToken);

        // Act
        var cancel = () => Store.CancelRunAsync(lease, new WorkflowError
        {
            Type = "Varig.WorkflowCanceledException",
            Message = "Canceled.",
        }, Start, CancellationToken);

        // Assert
        await cancel.ShouldThrowAsync<LeaseLostException>();
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull().Status.ShouldBe(WorkflowStatus.Pending);
    }

    [Fact]
    public async Task CancelingAChildRunWakesItsParentThatWaitsForIt()
    {
        // Arrange
        var parentLease = await CreateLeasedRunAsync("parent-1");
        await Store.ParkRunAsync(parentLease, wakeAt: null, [ChildWait("parent-1:child")], wakeOnCancel: true, CancellationToken);
        var childLease = await CreateLeasedChildRunAsync("parent-1:child", "parent-1");

        // Act
        await Store.CancelRunAsync(childLease, new WorkflowError
        {
            Type = "Varig.WorkflowCanceledException",
            Message = "Canceled.",
        }, Start.AddMinutes(1), CancellationToken);

        // Assert
        (await Store.GetRunAsync("parent-1", CancellationToken)).ShouldNotBeNull().WakeAt.ShouldBe(Start.AddMinutes(1));
    }

    [Fact]
    public async Task CancelingARunRequestsTheCancelOfItsUnfinishedChildrenWithItsReason()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("parent-1");
        await Store.RequestCancelAsync("parent-1", "The order was canceled.", Start, CancellationToken);
        await Store.CreateRunAsync(
            NewRun("parent-1:late-child") with { ParentWorkflowId = "parent-1", WakeAt = Start.AddDays(1) },
            CancellationToken);

        // Act
        await Store.CancelRunAsync(lease, new WorkflowError
        {
            Type = "Varig.WorkflowCanceledException",
            Message = "Canceled.",
        }, Start.AddMinutes(2), CancellationToken);

        // Assert
        var child = (await Store.GetRunAsync("parent-1:late-child", CancellationToken)).ShouldNotBeNull();
        child.CancelRequestedAt.ShouldBe(Start.AddMinutes(2));
        child.CancelReason.ShouldBe("The order was canceled.");
        child.WakeAt.ShouldBe(Start.AddMinutes(2));
    }

    [Fact]
    public async Task DeletingFinishedRunsDeletesTheRunsThatFinishedBeforeTheTimeWithTheirJournals()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("old");
        await Store.SaveJournalEntryAsync(lease, NewEntry("step-1"), CancellationToken);
        await Store.CompleteRunAsync(lease, "1", Start.AddMinutes(1), CancellationToken);
        await Store.CreateRunAsync(FinishedRun("recent", Start.AddMinutes(3)), CancellationToken);
        await Store.CreateRunAsync(NewRun("unfinished") with { WakeAt = Start.AddDays(1) }, CancellationToken);

        // Act
        var deleted = await Store.DeleteFinishedRunsAsync(Start.AddMinutes(2), maxCount: 10, CancellationToken);

        // Assert
        deleted.ShouldBe(1);
        (await Store.GetRunAsync("old", CancellationToken)).ShouldBeNull();
        (await Store.GetJournalAsync("old", CancellationToken)).ShouldBeEmpty();
        (await Store.GetRunAsync("recent", CancellationToken)).ShouldNotBeNull();
        (await Store.GetRunAsync("unfinished", CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task DeletingFinishedRunsDeletesTheRunsThatFinishedFirstUpToTheCount()
    {
        // Arrange
        await Store.CreateRunAsync(FinishedRun("third", Start.AddMinutes(3)), CancellationToken);
        await Store.CreateRunAsync(FinishedRun("first", Start.AddMinutes(1)), CancellationToken);
        await Store.CreateRunAsync(FinishedRun("second", Start.AddMinutes(2)), CancellationToken);

        // Act
        var deleted = await Store.DeleteFinishedRunsAsync(Start.AddMinutes(10), maxCount: 2, CancellationToken);

        // Assert
        deleted.ShouldBe(2);
        (await Store.GetRunAsync("first", CancellationToken)).ShouldBeNull();
        (await Store.GetRunAsync("second", CancellationToken)).ShouldBeNull();
        (await Store.GetRunAsync("third", CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task DeletingFinishedRunsKeepsAFinishedChildWhoseParentIsUnfinished()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("parent-1") with { WakeAt = Start.AddDays(1) }, CancellationToken);
        await Store.CreateRunAsync(FinishedRun("parent-1:child", Start) with { ParentWorkflowId = "parent-1" }, CancellationToken);

        // Act
        var deleted = await Store.DeleteFinishedRunsAsync(Start.AddMinutes(10), maxCount: 10, CancellationToken);

        // Assert
        deleted.ShouldBe(0);
        (await Store.GetRunAsync("parent-1:child", CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task DeletingFinishedRunsDeletesAChildWhoseParentIsFinishedOrDeleted()
    {
        // Arrange
        await Store.CreateRunAsync(FinishedRun("parent-1", Start.AddMinutes(30)), CancellationToken);
        await Store.CreateRunAsync(FinishedRun("parent-1:child", Start) with { ParentWorkflowId = "parent-1" }, CancellationToken);
        await Store.CreateRunAsync(FinishedRun("deleted:child", Start) with { ParentWorkflowId = "deleted" }, CancellationToken);

        // Act
        var deleted = await Store.DeleteFinishedRunsAsync(Start.AddMinutes(10), maxCount: 10, CancellationToken);

        // Assert
        deleted.ShouldBe(2);
        (await Store.GetRunAsync("parent-1", CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task DeletingEventsDeletesTheEventsPublishedBeforeTheTime()
    {
        // Arrange
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddMinutes(1)), CancellationToken);
        var kept = NewEvent("key-1", Start.AddMinutes(3));
        await Store.PublishEventAsync(kept, CancellationToken);

        // Act
        var deleted = await Store.DeleteEventsAsync(Start.AddMinutes(2), maxCount: 10, CancellationToken);

        // Assert
        deleted.ShouldBe(1);
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);
        (await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken)).ShouldNotBeNull().Id.ShouldBe(kept.Id);
    }

    [Fact]
    public async Task DeletingEventsKeepsTheEventsThatAnUnfinishedRunCanStillMatch()
    {
        // Arrange
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddMinutes(1)), CancellationToken);
        await Store.CreateRunAsync(NewRun("run-1") with { CreatedAt = Start.AddMinutes(2), WakeAt = Start.AddDays(1) }, CancellationToken);
        var matching = NewEvent("key-1", Start.AddMinutes(3));
        await Store.PublishEventAsync(matching, CancellationToken);

        // Act
        var deleted = await Store.DeleteEventsAsync(Start.AddMinutes(10), maxCount: 10, CancellationToken);

        // Assert
        deleted.ShouldBe(1);
        (await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken)).ShouldNotBeNull().Id.ShouldBe(matching.Id);
    }

    [Fact]
    public async Task DeletingEventsKeepsAnEventFromASlowerClockThatAnUnfinishedRunCanStillMatch()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1") with { CreatedAt = Start.AddMinutes(2), WakeAt = Start.AddDays(1) }, CancellationToken);
        var matching = NewEvent("key-1", Start.AddMinutes(1));
        await Store.PublishEventAsync(matching, CancellationToken);

        // Act
        var deleted = await Store.DeleteEventsAsync(Start.AddMinutes(10), maxCount: 10, CancellationToken);

        // Assert
        deleted.ShouldBe(0);
        (await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken)).ShouldBe(matching);
    }

    [Fact]
    public async Task DeletingEventsDeletesTheEventsPublishedFirstUpToTheCount()
    {
        // Arrange
        var latest = NewEvent("key-1", Start.AddMinutes(3));
        await Store.PublishEventAsync(latest, CancellationToken);
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddMinutes(1)), CancellationToken);
        await Store.PublishEventAsync(NewEvent("key-1", Start.AddMinutes(2)), CancellationToken);

        // Act
        var deleted = await Store.DeleteEventsAsync(Start.AddMinutes(10), maxCount: 2, CancellationToken);

        // Assert
        deleted.ShouldBe(2);
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);
        (await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken)).ShouldNotBeNull().Id.ShouldBe(latest.Id);
    }

    [Fact]
    public async Task DeletingARunDeletesItsChildrenTheirChildrenAndTheirJournals()
    {
        // Arrange
        var lease = await CreateLeasedRunAsync("parent-1");
        await Store.SaveJournalEntryAsync(lease, NewEntry("step-1"), CancellationToken);
        await Store.CompleteRunAsync(lease, "1", Start, CancellationToken);
        await Store.CreateRunAsync(FinishedRun("parent-1:child", Start) with { ParentWorkflowId = "parent-1" }, CancellationToken);
        await Store.CreateRunAsync(
            FinishedRun("parent-1:child:grandchild", Start) with { ParentWorkflowId = "parent-1:child" },
            CancellationToken);
        await Store.CreateRunAsync(FinishedRun("parent-2", Start), CancellationToken);

        // Act
        var deleted = await Store.DeleteRunAsync("parent-1", CancellationToken);

        // Assert
        deleted.ShouldBeTrue();
        (await Store.GetRunAsync("parent-1", CancellationToken)).ShouldBeNull();
        (await Store.GetJournalAsync("parent-1", CancellationToken)).ShouldBeEmpty();
        (await Store.GetRunAsync("parent-1:child", CancellationToken)).ShouldBeNull();
        (await Store.GetRunAsync("parent-1:child:grandchild", CancellationToken)).ShouldBeNull();
        (await Store.GetRunAsync("parent-2", CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task DeletingAnUnknownRunReturnsFalse()
    {
        // Act
        var deleted = await Store.DeleteRunAsync("run-1", CancellationToken);

        // Assert
        deleted.ShouldBeFalse();
    }

    [Fact]
    public async Task DeletingAnUnfinishedRunThrowsAndDeletesNothing()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);

        // Act
        var delete = () => Store.DeleteRunAsync("run-1", CancellationToken);

        // Assert
        await delete.ShouldThrowAsync<InvalidOperationException>();
        (await Store.GetRunAsync("run-1", CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task DeletingARunWithAnUnfinishedGrandchildThrowsAndDeletesNothing()
    {
        // Arrange
        await Store.CreateRunAsync(FinishedRun("parent-1", Start), CancellationToken);
        await Store.CreateRunAsync(FinishedRun("parent-1:child", Start) with { ParentWorkflowId = "parent-1" }, CancellationToken);
        await Store.CreateRunAsync(
            NewRun("parent-1:child:grandchild") with { ParentWorkflowId = "parent-1:child", WakeAt = Start.AddDays(1) },
            CancellationToken);

        // Act
        var delete = () => Store.DeleteRunAsync("parent-1", CancellationToken);

        // Assert
        var exception = await delete.ShouldThrowAsync<InvalidOperationException>();
        exception.Message.ShouldContain("'parent-1:child:grandchild'");
        (await Store.GetRunAsync("parent-1", CancellationToken)).ShouldNotBeNull();
        (await Store.GetRunAsync("parent-1:child", CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task DeletingAFinishedChildOfAnUnfinishedParentThrowsAndDeletesNothing()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("parent-1") with { WakeAt = Start.AddDays(1) }, CancellationToken);
        await Store.CreateRunAsync(FinishedRun("parent-1:child", Start) with { ParentWorkflowId = "parent-1" }, CancellationToken);

        // Act
        var delete = () => Store.DeleteRunAsync("parent-1:child", CancellationToken);

        // Assert
        var exception = await delete.ShouldThrowAsync<InvalidOperationException>();
        exception.Message.ShouldContain("'parent-1'");
        (await Store.GetRunAsync("parent-1:child", CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task TheStoreKeepsTheTraceContextOfARun()
    {
        // Arrange
        var run = NewRun("run-1") with
        {
            TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
            TraceState = "vendor=value",
        };

        // Act
        await Store.CreateRunAsync(run, CancellationToken);
        var acquired = (await AcquireAsync("instance-1", Start)).ShouldHaveSingleItem();
        var stored = await Store.GetRunAsync("run-1", CancellationToken);

        // Assert
        acquired.TraceParent.ShouldBe(run.TraceParent);
        acquired.TraceState.ShouldBe(run.TraceState);
        stored.ShouldNotBeNull().TraceParent.ShouldBe(run.TraceParent);
        stored.TraceState.ShouldBe(run.TraceState);
    }

    [Fact]
    public async Task TheStoreKeepsTheTraceContextOfAnEvent()
    {
        // Arrange
        await Store.CreateRunAsync(NewRun("run-1"), CancellationToken);
        var workflowEvent = NewEvent("key-1", Start) with
        {
            TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
            TraceState = "vendor=value",
        };
        await Store.PublishEventAsync(workflowEvent, CancellationToken);

        // Act
        var found = await Store.FindEventAsync("run-1", "Confirmed", "key-1", CancellationToken);

        // Assert
        found.ShouldBe(workflowEvent);
    }

    protected static WorkflowRun FinishedRun(string id, DateTimeOffset finishedAt) => NewRun(id) with
    {
        Status = WorkflowStatus.Completed,
        WakeAt = null,
        FinishedAt = finishedAt,
        Result = "1",
    };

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

    protected static EventWait Wait(string correlationKey) =>
        new() { Name = "wait-1", EventName = "Confirmed", CorrelationKey = correlationKey };

    protected static EventWait[] ReceivedOrRefused(string correlationKey) =>
    [
        new() { Name = "wait:0", EventName = "Received", CorrelationKey = correlationKey },
        new() { Name = "wait:1", EventName = "Refused", CorrelationKey = correlationKey },
    ];

    protected static EventWait ChildWait(string childWorkflowId) =>
        new() { Name = "child", EventName = WorkflowEvent.ChildFinishedEventName, CorrelationKey = childWorkflowId };

    protected static WorkflowEvent NewEvent(string correlationKey, DateTimeOffset publishedAt) => new()
    {
        Id = Guid.NewGuid(),
        EventName = "Confirmed",
        CorrelationKey = correlationKey,
        Payload = "{}",
        PublishedAt = publishedAt,
    };

    protected static OutboxMessage NewMessage(string id, DateTimeOffset dueAt) => new()
    {
        Id = id,
        WorkflowId = "run-1",
        MessageName = "Welcome",
        Payload = "{}",
        CreatedAt = Start,
        DueAt = dueAt,
    };

    protected abstract ValueTask<IWorkflowStore> CreateStoreAsync();

    protected virtual ValueTask DisposeStoreAsync() => ValueTask.CompletedTask;

    protected Task<IReadOnlyList<WorkflowRun>> AcquireAsync(string owner, DateTimeOffset now) =>
        Store.AcquireDueRunsAsync(owner, now, LeaseDuration, maxCount: 10, CancellationToken);

    protected Task<IReadOnlyList<OutboxMessage>> AcquireMessagesAsync(string owner, DateTimeOffset now, int maxCount = 10) =>
        Store.AcquireDueMessagesAsync(owner, now, LeaseDuration, maxCount, CancellationToken);

    protected Task SaveMessageAsync(WorkflowLease lease, OutboxMessage message) =>
        Store.SaveMessageAsync(
            lease,
            NewEntry(message.Id[(message.Id.IndexOf(':', StringComparison.Ordinal) + 1)..]) with { Kind = JournalEntryKind.Message },
            message,
            CancellationToken);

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
