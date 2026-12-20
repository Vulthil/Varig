using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>
/// Thrown by an <see cref="IWorkflowStore"/> when a write carries a lease that is no longer the run's current lease:
/// the lease expired and another instance acquired the run. The execution that holds the old lease must stop.
/// </summary>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed class LeaseLostException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="LeaseLostException"/> class.</summary>
    public LeaseLostException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="LeaseLostException"/> class with a message.</summary>
    /// <param name="message">The message that describes the loss.</param>
    public LeaseLostException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="LeaseLostException"/> class with a message and a cause.</summary>
    /// <param name="message">The message that describes the loss.</param>
    /// <param name="innerException">The exception that caused the loss.</param>
    public LeaseLostException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="LeaseLostException"/> class for a lost lease.</summary>
    /// <param name="lease">The lease that is no longer current.</param>
    /// <exception cref="ArgumentNullException"><paramref name="lease"/> is <see langword="null"/>.</exception>
    public LeaseLostException(WorkflowLease lease)
        : base(CreateMessage(lease)) => Lease = lease;

    /// <summary>Gets the lease that is no longer current.</summary>
    /// <value>The lost lease; <see langword="null"/> when the exception was created without one.</value>
    public WorkflowLease? Lease { get; }

    private static string CreateMessage(WorkflowLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return $"Lease {lease.Id} of '{lease.Owner}' on workflow run '{lease.WorkflowId}' is no longer current.";
    }
}
