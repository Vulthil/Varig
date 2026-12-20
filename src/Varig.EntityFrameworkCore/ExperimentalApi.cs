using System.Diagnostics.CodeAnalysis;

namespace Varig.EntityFrameworkCore;

internal static class ExperimentalApi
{
    public const string StoreContract = "VARIG9001";

    [SuppressMessage("Major Code Smell", "S1075", Justification = "An attribute argument must be a constant, and the URL is the published docs page.")]
    public const string StoreContractUrl = "https://vulthil.github.io/Varig/main/articles/analyzers.html#varig9001";
}
