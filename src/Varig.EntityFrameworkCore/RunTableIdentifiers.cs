using System.Diagnostics.CodeAnalysis;

namespace Varig.EntityFrameworkCore;

/// <summary>
/// The names of the runs table and the columns that an <see cref="IRunPickupQuery"/> or an
/// <see cref="INewestRunNumberQuery"/> needs, as the application's <c>DbContext</c> maps them. Each name is delimited for
/// SQL, so the query can use it as it is.
/// </summary>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record RunTableIdentifiers
{
    /// <summary>Gets the runs table.</summary>
    /// <value>The delimited table name, with its schema when it has one.</value>
    public required string Table { get; init; }

    /// <summary>Gets the column with the time a run is due.</summary>
    /// <value>The delimited column name.</value>
    public required string WakeAt { get; init; }

    /// <summary>Gets the column with the time a run's lease ends.</summary>
    /// <value>The delimited column name.</value>
    public required string LeaseExpiresAt { get; init; }

    /// <summary>Gets the column with the time a run was created.</summary>
    /// <value>The delimited column name.</value>
    public required string CreatedAt { get; init; }

    /// <summary>Gets the column with the number that the database gave a run.</summary>
    /// <value>The delimited column name.</value>
    public required string Number { get; init; }
}
