using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Varig.Messaging;
using Varig.Runtime;
using Varig.Tests.Runtime.Fixtures;

namespace Varig.Tests.Runtime;

public sealed class MetricsTests : IDisposable
{
    private const string WorkflowName = "varig.workflow.name";
    private const string ErrorType = "error.type";

    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly MetricRecorder _metrics = new();

    [Fact]
    public async Task AFinishedRunCountsItsStatusAndRecordsTheTimeFromItsStart()
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 1, CatchFailure: false), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        var finished = _metrics.Measurements("varig.run.finished").ShouldHaveSingleItem();
        finished.Value.ShouldBe(1);
        finished.Tags[WorkflowName].ShouldBe("FlakyWorkflow");
        finished.Tags["varig.run.status"].ShouldBe("completed");
        var duration = _metrics.Measurements("varig.run.duration").ShouldHaveSingleItem();
        duration.Value.ShouldBe(60);
        duration.Tags["varig.run.status"].ShouldBe("completed");
    }

    [Fact]
    public async Task FailedAndCanceledRunsAreCountedByTheirStatus()
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 3, CatchFailure: false), _cancellationToken);
        await host.StartAsync<BookingWorkflow>("trip-1", new BookingInput("payment-1"), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Act
        await host.CancelAsync("trip-1", "The customer canceled the trip.", _cancellationToken);

        // Assert
        _metrics.Measurements("varig.run.finished").Select(finished => finished.Tags["varig.run.status"]).ShouldBe(["failed", "canceled"]);
    }

    [Fact]
    public async Task EachExecutionRecordsItsOutcomeAndIsActiveOnlyWhileItRuns()
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 1, CatchFailure: false), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        _metrics.Measurements("varig.execution.duration")
            .Select(execution => execution.Tags["varig.execution.outcome"])
            .ShouldBe(["parked", "completed"]);
        var active = _metrics.Measurements("varig.execution.active");
        active.Select(change => change.Value).ShouldBe([1, -1, 1, -1]);
        active.ShouldAllBe(change => Equals(change.Tags[WorkflowName], "FlakyWorkflow"));
    }

    [Fact]
    public async Task EachStepAttemptRecordsItsDurationAndTheTypeOfItsError()
    {
        // Arrange
        await using var host = CreateHost();
        await host.StartAsync<FlakyWorkflow>("flaky-1", new FlakyInput(Failures: 1, CatchFailure: false), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        // Assert
        var attempts = _metrics.Measurements("varig.step.duration");
        attempts.Count.ShouldBe(2);
        attempts.ShouldAllBe(attempt => Equals(attempt.Tags[WorkflowName], "FlakyWorkflow"));
        attempts[0].Tags[ErrorType].ShouldBe("System.TimeoutException");
        attempts[1].Tags.ShouldNotContainKey(ErrorType);
    }

    [Fact]
    public async Task EverySendOfAMessageIsCountedWithTheTypeOfItsError()
    {
        // Arrange
        await using var host = MessagingHost.Create(services => services
            .AddSingleton<IMessageTransport, FailingTransport>()
            .AddSingleton<IMeterFactory>(_metrics));
        ((FailingTransport)host.Services.GetRequiredService<IMessageTransport>()).Failures = 1;
        await host.StartAsync<SignupWorkflow>("signup-1", new SignupInput("account-1", "ada@example.com"), _cancellationToken);

        // Act
        await host.AdvanceTimeAsync(TimeSpan.FromSeconds(1), _cancellationToken);

        // Assert
        var sends = _metrics.Measurements("varig.message.sent");
        sends.Select(send => send.Tags["varig.message.name"]).ShouldBe(["WelcomeEmail", "WelcomeEmail"]);
        sends[0].Tags[ErrorType].ShouldBe("System.TimeoutException");
        sends[1].Tags.ShouldNotContainKey(ErrorType);
    }

    [Fact]
    public void WithoutAMeterFactoryVarigReportsThroughAMeterOfItsOwn()
    {
        // Arrange
        var workflowName = $"workflow-{Guid.NewGuid()}";
        var values = new List<double>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == VarigTelemetry.MeterName && instrument.Name == "varig.run.duration")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
        {
            if (tags.ToArray().Contains(new KeyValuePair<string, object?>(WorkflowName, workflowName)))
            {
                values.Add(value);
            }
        });
        listener.Start();
        using var metrics = new VarigMetrics(meterFactory: null);

        // Act
        metrics.RunFinished(workflowName, "completed", TimeSpan.FromSeconds(3));

        // Assert
        values.ShouldBe([3]);
    }

    public void Dispose() => _metrics.Dispose();

    private Testing.WorkflowTestHost CreateHost() => TestHost.Create(services => services.AddSingleton<IMeterFactory>(_metrics));
}
