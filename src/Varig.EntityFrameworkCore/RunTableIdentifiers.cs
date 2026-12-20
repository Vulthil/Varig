using System.Diagnostics.CodeAnalysis;

namespace Varig.EntityFrameworkCore;

/// <summary>
/// The names of the runs table and the columns that an <see cref="IRunPickupQuery"/> needs, as the application's
/// <c>DbContext</c> maps them. Each name is delimited for SQL, so the query can use it as it is.
/// </summary>
/// <param name="Table">The runs table, with its schema when it has one.</param>
/// <param name="WakeAt">The column with the time a run is due.</param>
/// <param name="LeaseExpiresAt">The column with the time a run's lease ends.</param>
/// <param name="CreatedAt">The column with the time a run was created.</param>
[Experimental(ExperimentalApi.StoreContract, UrlFormat = ExperimentalApi.StoreContractUrl)]
public sealed record RunTableIdentifiers(string Table, string WakeAt, string LeaseExpiresAt, string CreatedAt);
