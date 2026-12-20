using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>A relay's claim on an outbox message while it hands the message to the transport.</summary>
/// <param name="MessageId">The message's id.</param>
/// <param name="Id">The lease's id. Every acquisition gets a new one.</param>
/// <param name="Owner">The engine instance that holds the lease.</param>
/// <param name="ExpiresAt">When another relay may take the message.</param>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record MessageLease(string MessageId, Guid Id, string Owner, DateTimeOffset ExpiresAt);
