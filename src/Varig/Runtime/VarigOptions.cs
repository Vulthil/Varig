using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;

namespace Varig.Runtime;

internal sealed class VarigOptions
{
    private const string ReservedEventNamePrefix = "Varig.";

    private readonly Dictionary<string, WorkflowRegistration> _workflowsByName = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, WorkflowRegistration> _workflowsByType = [];
    private readonly Dictionary<Type, string> _eventNames = [];

    public JsonSerializerOptions JsonSerializerOptions { get; } = new(JsonSerializerDefaults.Web);

    public RetryPolicy DefaultRetryPolicy { get; set; } = RetryPolicy.None;

    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(5);

    public bool WorkerEnabled { get; set; } = true;

    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(1);

    public int MaxConcurrentRuns { get; set; } = 10;

    public string Owner { get; } = $"{Environment.MachineName}/{Environment.ProcessId}";

    public void AddWorkflow(string name, Type workflowType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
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

    public string GetEventName(Type eventType) =>
        _eventNames.TryGetValue(eventType, out var name) ? name : eventType.Name;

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
