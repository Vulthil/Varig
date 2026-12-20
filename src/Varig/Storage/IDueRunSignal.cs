using System.Diagnostics.CodeAnalysis;

namespace Varig.Storage;

/// <summary>
/// Tells the worker that runs may have become due, so it looks for them at once instead of at the end of the polling
/// interval. A storage provider registers it, such as Varig.Npgsql with PostgreSQL's <c>LISTEN</c> and <c>NOTIFY</c>.
/// </summary>
/// <remarks>
/// <para>
/// The worker still looks for due runs every <see cref="VarigBuilder.PollingInterval"/>. Polling finds the runs that no
/// signal announces, such as a run whose timer came due, and the runs of a signal that was lost.
/// </para>
/// <para>Only the worker calls <see cref="WaitAsync"/>, and it makes one call at a time.</para>
/// </remarks>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public interface IDueRunSignal
{
    /// <summary>Waits until runs may have become due.</summary>
    /// <param name="cancellationToken">
    /// A token that ends the wait. The worker cancels it when the polling interval ends first, and when it stops.
    /// </param>
    /// <returns>
    /// A task that completes when a run may have become due since the previous wait completed. A signal that arrives
    /// while no wait is in progress completes the next wait at once, so the worker misses no signal between two waits.
    /// </returns>
    Task WaitAsync(CancellationToken cancellationToken);
}
