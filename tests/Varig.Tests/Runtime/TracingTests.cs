using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Varig.Messaging;
using Varig.Shared;
using Varig.Testing;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

[Collection(nameof(ActivityListenerCollection))]
public sealed class TracingTests
{
    private const string ErrorType = "error.type";
    private const string Outcome = "varig.execution.outcome";

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARunKeepsTheTraceOfTheCodeThatStartedIt()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = TestHost.Create();

        // Act
        var run = await host.Client.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Assert
        var start = spans.Single("start OrderWorkflow");
        start.Kind.ShouldBe(ActivityKind.Producer);
        start.ParentSpanId.ShouldBe(spans.Root.SpanId);
        start.GetTagItem("varig.workflow.name").ShouldBe("OrderWorkflow");
        start.GetTagItem("varig.workflow.id").ShouldBe("order-1");
        run.TraceParent.ShouldBe(start.Id);
    }

    [Fact]
    public async Task EveryExecutionOfARunIsASpanInTheTraceThatStartedIt()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = TestHost.Create();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 1, CatchFailure: false), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        var start = spans.Single("start FlakyWorkflow");
        var executions = spans.Named("execute FlakyWorkflow");
        executions.Select(execution => execution.GetTagItem(Outcome)).ShouldBe(["parked", "completed"]);
        executions.ShouldAllBe(execution =>
            execution.ParentSpanId == start.SpanId
            && execution.Kind == ActivityKind.Consumer
            && Equals(execution.GetTagItem("varig.workflow.id"), "flaky-1")
            && Equals(execution.GetTagItem("varig.workflow.version"), 1));
    }

    [Fact]
    public async Task EachAttemptOfAStepIsASpanOfItsExecution()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = TestHost.Create();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 1, CatchFailure: false), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        var executions = spans.Named("execute FlakyWorkflow");
        var attempts = spans.Named("step call");
        attempts.Select(attempt => attempt.ParentSpanId).ShouldBe(executions.Select(execution => execution.SpanId));
        attempts.Select(attempt => (int)attempt.GetTagItem("varig.step.attempt")!).ShouldBe([1, 2]);
        attempts.ShouldAllBe(attempt => Equals(attempt.GetTagItem("varig.step.name"), "call"));
        attempts[0].Status.ShouldBe(ActivityStatusCode.Error);
        attempts[0].GetTagItem(ErrorType).ShouldBe("System.TimeoutException");
        attempts[1].Status.ShouldBe(ActivityStatusCode.Unset);
    }

    [Fact]
    public async Task EachSendOfAMessageIsASpanInTheTraceOfTheExecutionThatSentIt()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = MessagingHost.Create(services => services.AddSingleton<IMessageTransport, FailingTransport>());
        var transport = (FailingTransport)host.Services.GetRequiredService<IMessageTransport>();
        transport.Failures = 1;
        await host.StartAsync<SignupWorkflow>("signup-1", new SignupInput("account-1", "ada@example.com"), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromSeconds(1), _cancellationToken);

        // Assert
        var execution = spans.Single("execute SignupWorkflow");
        var sends = spans.Named("send WelcomeEmail");
        sends.Count.ShouldBe(2);
        sends.ShouldAllBe(send =>
            send.ParentSpanId == execution.SpanId
            && send.Kind == ActivityKind.Producer
            && Equals(send.GetTagItem("varig.message.name"), "WelcomeEmail")
            && Equals(send.GetTagItem("varig.message.id"), "signup-1:welcome")
            && Equals(send.GetTagItem("varig.workflow.id"), "signup-1"));
        sends[0].Status.ShouldBe(ActivityStatusCode.Error);
        sends[0].GetTagItem(ErrorType).ShouldBe("System.TimeoutException");
        sends[1].Status.ShouldBe(ActivityStatusCode.Unset);
        transport.Activities.ShouldBe([sends[0], sends[1]]);
    }

    [Fact]
    public async Task AnExecutionThatTakesAnEventLinksToTheSpanThatPublishedIt()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = MessagingHost.Create();
        await host.StartAsync<SignupWorkflow>("signup-1", new SignupInput("account-1", "ada@example.com"), _cancellationToken);

        // Act
        await host.PublishEventAsync("account-1", new EmailDelivered("account-1", "delivered"), _cancellationToken);

        // Assert
        var publish = spans.Single("publish EmailDelivered");
        publish.Kind.ShouldBe(ActivityKind.Producer);
        publish.ParentSpanId.ShouldBe(spans.Root.SpanId);
        publish.GetTagItem("varig.event.name").ShouldBe("EmailDelivered");
        publish.GetTagItem("varig.event.correlation_key").ShouldBe("account-1");
        var executions = spans.Named("execute SignupWorkflow");
        executions.Count.ShouldBe(2);
        executions[0].Links.ShouldBeEmpty();
        executions[1].Links.ShouldHaveSingleItem().Context.SpanId.ShouldBe(publish.SpanId);
    }

    [Fact]
    public async Task AnExecutionThatTakesAReceivedEventLinksToTheSpanThatReceivedIt()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = MessagingHost.Create();
        await host.StartAsync<SignupWorkflow>("signup-1", new SignupInput("account-1", "ada@example.com"), _cancellationToken);
        spans.Root.TraceStateString = "vendor=value";

        // Act
        await host.ReceiveEventAsync(new EmailDelivered("account-1", "delivered"), "message-1", _cancellationToken);

        // Assert
        var link = spans.Named("execute SignupWorkflow")[1].Links.ShouldHaveSingleItem();
        link.Context.SpanId.ShouldBe(spans.Root.SpanId);
        link.Context.TraceState.ShouldBe("vendor=value");
    }

    [Fact]
    public async Task ARunThatAnEventStartsBelongsToTheTraceOfTheEvent()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = WorkflowTestHost.Create(varig => FulfilmentWorkflow.Register(varig));

        // Act
        await host.PublishEventAsync("order-1", new OrderPaid("order-1", 25), _cancellationToken);
        await host.PublishEventAsync("order-1", new OrderConfirmed("order-1"), _cancellationToken);

        // Assert
        var start = spans.Single("start FulfilmentWorkflow");
        start.ParentSpanId.ShouldBe(spans.Single("publish OrderPaid").SpanId);
        start.GetTagItem("varig.workflow.id").ShouldBe("order-1");
        spans.Named("execute FulfilmentWorkflow").ShouldAllBe(execution => execution.ParentSpanId == start.SpanId);
    }

    [Fact]
    public async Task APublishThatTheStoreRefusesIsAnError()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var harness = new ExecutionHarness();
        harness.Store.FailPublishes(1);

        // Act
        var publish = () => harness.Client.PublishEventAsync("service-1", new ProvisionConfirmed("ok"), _cancellationToken);

        // Assert
        await publish.ShouldThrowAsync<InvalidOperationException>();
        var span = spans.Single("publish ProvisionConfirmed");
        span.Status.ShouldBe(ActivityStatusCode.Error);
        span.GetTagItem(ErrorType).ShouldBe("System.InvalidOperationException");
    }

    [Fact]
    public async Task AChildRunExecutesInTheTraceOfItsParent()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = TestHost.Create();

        // Act
        await host.StartAsync<SingleChildWorkflow>("parent-1", new ChildRequest("router"), _cancellationToken);

        // Assert
        var childStart = spans.Single("start ProvisionChildWorkflow");
        childStart.GetTagItem("varig.workflow.id").ShouldBe("parent-1:child");
        spans.Named("execute SingleChildWorkflow").ShouldContain(execution => execution.SpanId == childStart.ParentSpanId);
        var childExecutions = spans.Named("execute ProvisionChildWorkflow");
        childExecutions.ShouldNotBeEmpty();
        childExecutions.ShouldAllBe(execution => execution.ParentSpanId == childStart.SpanId);
    }

    [Fact]
    public async Task AFailedRunMarksItsLastExecutionAsAnError()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = TestHost.Create();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 3, CatchFailure: false), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        var last = spans.Named("execute FlakyWorkflow")[^1];
        last.GetTagItem(Outcome).ShouldBe("failed");
        last.Status.ShouldBe(ActivityStatusCode.Error);
        last.GetTagItem(ErrorType).ShouldBe(typeof(StepFailedException).FullName);
    }

    [Fact]
    public async Task ACanceledRunEndsItsLastExecutionAsCanceledWithoutAnError()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = TestHost.Create();
        await host.StartAsync<BookingWorkflow>("trip-1", new BookingInput("payment-1"), _cancellationToken);

        // Act
        await host.CancelAsync("trip-1", "The customer canceled the trip.", _cancellationToken);

        // Assert
        var last = spans.Named("execute BookingWorkflow")[^1];
        last.GetTagItem(Outcome).ShouldBe("canceled");
        last.Status.ShouldBe(ActivityStatusCode.Unset);
    }

    [Fact]
    public async Task AnExecutionThatTheStoreInterruptsIsAnError()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = TestHost.Create();
        host.SimulateCrash("reserve", CrashPoint.BeforeSave);

        // Act
        await host.StartAsync<OrderWorkflow>("order-1", new OrderInput("1"), _cancellationToken);

        // Assert
        var executions = spans.Named("execute OrderWorkflow");
        executions.Select(execution => execution.GetTagItem(Outcome)).ShouldBe(["interrupted", "completed"]);
        executions[0].Status.ShouldBe(ActivityStatusCode.Error);
        executions[0].GetTagItem(ErrorType).ShouldBe(typeof(SimulatedCrashException).FullName);
    }

    [Fact]
    public async Task AnExecutionThatAShutdownStopsIsNotAnError()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var harness = new ExecutionHarness();
        await harness.StartRunsAsync("run-1");
        await harness.Worker.StartAsync(_cancellationToken);
        await harness.Gate.WaitForStartAsync(_cancellationToken);

        // Act
        await harness.Worker.StopAsync(_cancellationToken);

        // Assert
        var execution = spans.Single("execute GatedWorkflow");
        execution.GetTagItem(Outcome).ShouldBe("interrupted");
        execution.Status.ShouldBe(ActivityStatusCode.Unset);
    }

    [Fact]
    public async Task ARunOfAWorkflowThatThisInstanceDoesNotKnowParks()
    {
        // Arrange
        using var spans = new ActivityRecorder();
        await using var host = TestHost.Create();
        var now = host.TimeProvider.GetUtcNow();
        await host.Store().CreateRunAsync(
            new WorkflowRun
            {
                Id = "unknown-1",
                WorkflowName = "UnknownWorkflow",
                Input = "{}",
                Status = WorkflowStatus.Pending,
                CreatedAt = now,
                WakeAt = now,
            },
            _cancellationToken);

        // Act
        await host.RunUntilIdleAsync(_cancellationToken);

        // Assert
        spans.Single("execute UnknownWorkflow").GetTagItem(Outcome).ShouldBe("parked");
    }

    [Fact]
    public async Task ARunWithoutAStoredTraceExecutesInTheTraceOfTheCodeThatExecutesIt()
    {
        // Arrange
        await using var host = TestHost.Create();
        Activity.Current = null;
        var run = host.Services.GetRequiredService<IWorkflowRunFactory>().CreateRun<OrderWorkflow>("order-1", new OrderInput("1"));
        using var spans = new ActivityRecorder();
        await host.Store().CreateRunAsync(run, _cancellationToken);

        // Act
        await host.RunUntilIdleAsync(_cancellationToken);

        // Assert
        run.TraceParent.ShouldBeNull();
        spans.Single("execute OrderWorkflow").ParentSpanId.ShouldBe(spans.Root.SpanId);
    }

    [Theory]
    [InlineData(512, true)]
    [InlineData(513, false)]
    public async Task ARunKeepsATraceStateOfUpTo512Characters(int length, bool kept)
    {
        // Arrange
        await using var host = TestHost.Create();
        var factory = host.Services.GetRequiredService<IWorkflowRunFactory>();
        using var trace = new Activity("test");
        trace.SetIdFormat(ActivityIdFormat.W3C);
        trace.Start();
        trace.TraceStateString = "vendor=" + new string('a', length - "vendor=".Length);

        // Act
        var run = factory.CreateRun<OrderWorkflow>("order-1", new OrderInput("1"));

        // Assert
        run.TraceParent.ShouldBe(trace.Id);
        run.TraceState.ShouldBe(kept ? trace.TraceStateString : null);
    }
}
