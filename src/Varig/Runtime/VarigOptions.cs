using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using Varig.Messaging;

namespace Varig.Runtime;

internal sealed class VarigOptions : IEventRegistry
{
    private const string ReservedEventNamePrefix = "Varig.";

    private readonly Dictionary<string, WorkflowRegistration> _workflowsByName = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, WorkflowRegistration> _workflowsByType = [];
    private readonly Dictionary<Type, string> _eventNames = [];
    private readonly Dictionary<Type, Func<object, string>> _correlationKeys = [];
    private readonly Dictionary<Type, List<EventStart>> _eventStarts = [];
    private readonly Dictionary<string, Type> _messageTypesByName = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, string> _messageNamesByType = [];

    public JsonSerializerOptions JsonSerializerOptions { get; } = new(JsonSerializerDefaults.Web);

    public RetryPolicy DefaultRetryPolicy { get; set; } = RetryPolicy.None;

    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(5);

    public bool WorkerEnabled { get; set; } = true;

    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(1);

    public int MaxConcurrentRuns { get; set; } = 10;

    public TimeSpan? FinishedRunRetention { get; set; } = TimeSpan.FromDays(30);

    public string Owner { get; } = $"{Environment.MachineName}/{Environment.ProcessId}";

    public void AddWorkflow(string name, Type workflowType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (workflowType.IsAbstract)
        {
            throw new ArgumentException(
                $"'{workflowType}' is abstract. Register a workflow class that the engine can create.",
                nameof(workflowType));
        }

        var typeArguments = FindWorkflowTypeArguments(workflowType) ?? throw new ArgumentException(
            $"'{workflowType}' does not derive from Workflow<TInput, TResult>.",
            nameof(workflowType));

        if (_workflowsByName.TryGetValue(name, out var existing) && existing.WorkflowType != workflowType)
        {
            throw new InvalidOperationException(
                $"The workflow name '{name}' is already registered for '{existing.WorkflowType}'.");
        }

        if (_workflowsByType.TryGetValue(workflowType, out existing) && existing.Name != name)
        {
            throw new InvalidOperationException(
                $"'{workflowType}' is already registered under the workflow name '{existing.Name}'.");
        }

        var versionAttribute = workflowType.GetCustomAttribute<WorkflowVersionAttribute>(inherit: false);
        var version = versionAttribute?.Version ?? 1;
        var minimumVersion = versionAttribute?.MinimumVersion ?? 1;
        if (version < 1)
        {
            throw new ArgumentException(
                $"The version of '{workflowType}' is {version}. A workflow version is 1 or higher.",
                nameof(workflowType));
        }

        if (minimumVersion < 1 || minimumVersion > version)
        {
            throw new ArgumentException(
                $"The minimum version of '{workflowType}' is {minimumVersion}. It must be from 1 to the workflow's version, {version}.",
                nameof(workflowType));
        }

        var registration = new WorkflowRegistration(
            name,
            workflowType,
            typeArguments[0],
            typeArguments[1],
            version,
            minimumVersion);
        _workflowsByName[name] = registration;
        _workflowsByType[workflowType] = registration;
    }

    public bool TryGetWorkflow(string name, [NotNullWhen(true)] out WorkflowRegistration? registration) =>
        _workflowsByName.TryGetValue(name, out registration);

    public WorkflowRegistration GetWorkflow(Type workflowType) =>
        _workflowsByType.TryGetValue(workflowType, out var registration)
            ? registration
            : throw new InvalidOperationException(
                $"'{workflowType}' is not registered. Register it with AddWorkflow in AddVarig.");

    public void AddEventName(Type eventType, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // A finished child run wakes its parent with an event of Varig's own, which an application event must never
        // look like.
        if (name.StartsWith(ReservedEventNamePrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"The event name '{name}' starts with '{ReservedEventNamePrefix}', which Varig reserves for its own events.",
                nameof(name));
        }

        var holder = _eventNames.FirstOrDefault(pair => pair.Value == name && pair.Key != eventType).Key;
        if (holder is not null)
        {
            throw new InvalidOperationException($"The event name '{name}' is already registered for '{holder}'.");
        }

        _eventNames[eventType] = name;
    }

    public string GetEventName(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        return _eventNames.TryGetValue(eventType, out var name) ? name : eventType.Name;
    }

    public bool HasCorrelationKey(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        return _correlationKeys.ContainsKey(eventType);
    }

    public void AddCorrelationKey<TEvent>(Func<TEvent, string> correlationKey)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(correlationKey);
        _correlationKeys[typeof(TEvent)] = workflowEvent => correlationKey((TEvent)workflowEvent);
    }

    public string GetCorrelationKey(Type eventType, object workflowEvent)
    {
        if (!_correlationKeys.TryGetValue(eventType, out var correlationKey))
        {
            throw new InvalidOperationException(
                $"'{eventType}' has no correlation key. Register one with AddEvent<{eventType.Name}>(workflowEvent => ...) in AddVarig.");
        }

        return ReadEvent("correlation key", eventType, workflowEvent, correlationKey);
    }

    public void AddEventStart<TEvent, TWorkflow>(Func<TEvent, string, string> workflowId, Func<TEvent, string, object> input)
        where TEvent : class
        where TWorkflow : Workflow
    {
        if (!_eventStarts.TryGetValue(typeof(TEvent), out var starts))
        {
            starts = [];
            _eventStarts[typeof(TEvent)] = starts;
        }

        starts.Add(new EventStart(
            (workflowEvent, correlationKey) => workflowId((TEvent)workflowEvent, correlationKey),
            (workflowEvent, correlationKey) => input((TEvent)workflowEvent, correlationKey),
            static (runFactory, id, runInput) => runFactory.CreateRun<TWorkflow>(id, runInput)));
    }

    public static void EnsureTakesString(Type workflowType)
    {
        var inputType = FindWorkflowTypeArguments(workflowType)?[0];
        if (inputType?.IsAssignableFrom(typeof(string)) == false)
        {
            throw new InvalidOperationException(
                $"The input of '{workflowType}' is '{inputType}', so it cannot be the event's correlation key, which is a string. Make the input from the event: StartOnEvent<TEvent, {workflowType.Name}>(workflowEvent => ...).");
        }
    }

    public IReadOnlyList<WorkflowRun> CreateRunsToStart(
        Type eventType,
        object workflowEvent,
        string correlationKey,
        IWorkflowRunFactory runFactory) =>
        _eventStarts.TryGetValue(eventType, out var starts)
            ? [.. starts.Select(start => start.CreateRun(
                runFactory,
                ReadEvent("workflow id", eventType, workflowEvent, read => start.ReadWorkflowId(read, correlationKey)),
                ReadEvent("workflow input", eventType, workflowEvent, read => start.ReadInput(read, correlationKey))))]
            : [];

    public void AddMessage(string name, Type messageType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_messageTypesByName.TryGetValue(name, out var holder) && holder != messageType)
        {
            throw new InvalidOperationException($"The message name '{name}' is already registered for '{holder}'.");
        }

        if (_messageNamesByType.TryGetValue(messageType, out var existing) && existing != name)
        {
            throw new InvalidOperationException($"'{messageType}' is already registered under the message name '{existing}'.");
        }

        _messageTypesByName[name] = messageType;
        _messageNamesByType[messageType] = name;
    }

    public string GetMessageName(Type messageType) =>
        _messageNamesByType.TryGetValue(messageType, out var name)
            ? name
            : throw new InvalidOperationException(
                $"'{messageType}' is not registered. Register it with AddMessage in AddVarig.");

    public bool TryGetMessageType(string name, [NotNullWhen(true)] out Type? messageType) =>
        _messageTypesByName.TryGetValue(name, out messageType);

    private static TValue ReadEvent<TValue>(string valueName, Type eventType, object workflowEvent, Func<object, TValue?> selector)
        where TValue : class
    {
        TValue? value;
        try
        {
            value = selector(workflowEvent);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The selector is application code that reads the event, so its failure means the event is malformed, as a
            // null value does; a transport then sets the message aside instead of trying it again.
            throw new ArgumentException(
                $"The {valueName} of the '{eventType}' event could not be read: {exception.Message}",
                nameof(workflowEvent),
                exception);
        }

        return value ?? throw new ArgumentException($"The {valueName} of the '{eventType}' event is null.", nameof(workflowEvent));
    }

    private static Type[]? FindWorkflowTypeArguments(Type workflowType)
    {
        for (var type = workflowType; type is not null; type = type.BaseType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Workflow<,>))
            {
                return type.GetGenericArguments();
            }
        }

        return null;
    }
}
