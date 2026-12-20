using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>A relay's claim on an outbox message while it hands the message to the transport.</summary>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record MessageLease
{
    /// <summary>Gets the id of the leased message.</summary>
    /// <value>The message id.</value>
    public required string MessageId { get; init; }

    /// <summary>Gets the lease's id.</summary>
    /// <value>A new id for every acquisition.</value>
    public required Guid Id { get; init; }

    /// <summary>Gets the engine instance that holds the lease.</summary>
    /// <value>The instance's owner name.</value>
    public required string Owner { get; init; }

    /// <summary>Gets when another relay may take the message.</summary>
    /// <value>The expiry time.</value>
    public required DateTimeOffset ExpiresAt { get; init; }
}
