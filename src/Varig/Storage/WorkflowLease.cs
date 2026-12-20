using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>An engine instance's exclusive, time-limited right to execute a workflow run.</summary>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record WorkflowLease
{
    /// <summary>Gets the id of the leased run.</summary>
    /// <value>The workflow id.</value>
    public required string WorkflowId { get; init; }

    /// <summary>Gets the lease's id.</summary>
    /// <value>
    /// A new id for every acquisition. The store accepts a write only with the run's current lease id, so an instance
    /// whose lease expired and was acquired by another instance can never overwrite the newer execution.
    /// </value>
    public required Guid Id { get; init; }

    /// <summary>Gets the instance that holds the lease.</summary>
    /// <value>The instance's owner name, for diagnostics.</value>
    public required string Owner { get; init; }

    /// <summary>Gets when the lease ends unless the holder renews it.</summary>
    /// <value>The expiry time.</value>
    public required DateTimeOffset ExpiresAt { get; init; }
}
