using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>An event a parked run waits for. A published event with the same name and correlation key wakes the run.</summary>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record EventWait
{
    /// <summary>Gets the name of the wait in the run's journal.</summary>
    /// <value>
    /// The operation name the workflow gave the wait. A wait for any of several events is one <see cref="EventWait"/> per
    /// event, and each has its own name: the operation name, <c>':'</c> and a number.
    /// </value>
    public required string Name { get; init; }

    /// <summary>Gets the name of the event the run waits for.</summary>
    /// <value>The name the event type is registered under.</value>
    public required string EventName { get; init; }

    /// <summary>Gets the key that matches an event to the wait.</summary>
    /// <value>The correlation key.</value>
    public required string CorrelationKey { get; init; }
}
