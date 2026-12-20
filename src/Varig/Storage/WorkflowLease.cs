using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>An engine instance's exclusive, time-limited right to execute a workflow run.</summary>
/// <param name="WorkflowId">The id of the leased run.</param>
/// <param name="Id">
/// A new id for every acquisition. The store accepts a write only with the run's current lease id, so an instance
/// whose lease expired and was acquired by another instance can never overwrite the newer execution.
/// </param>
/// <param name="Owner">The instance that holds the lease, for diagnostics.</param>
/// <param name="ExpiresAt">When the lease ends unless the holder renews it.</param>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record WorkflowLease(string WorkflowId, Guid Id, string Owner, DateTimeOffset ExpiresAt);
