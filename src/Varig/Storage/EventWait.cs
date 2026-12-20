using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>An event a parked run waits for. A published event with the same type and correlation key wakes the run.</summary>
/// <param name="Name">The name of the wait in the run's journal.</param>
/// <param name="EventType">The stable name of the event type.</param>
/// <param name="CorrelationKey">The key that matches an event to the wait.</param>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record EventWait(string Name, string EventType, string CorrelationKey);
