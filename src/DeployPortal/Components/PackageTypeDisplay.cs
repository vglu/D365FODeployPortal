using MudBlazor;
using DeployPortal.Models;

namespace DeployPortal.Components;

/// <summary>
/// The single source of truth for how a package type (<see cref="Package.PackageType"/>)
/// is shown in the UI: colour and a short hint explaining the type. Keeps Packages,
/// PackageDetails and Deploy from diverging (they previously each had a private
/// <c>PkgTypeColor</c>). Render through <c>PackageTypeChip</c>.
/// </summary>
public static class PackageTypeDisplay
{
    /// <summary>
    /// Colour by type. Merged → Warning (synthetic, double-check), Unified → Success
    /// (deploy-ready), Other → Warning (unknown shape, may not deploy), LCS → Default
    /// (raw input format, must be converted before PAC can deploy it).
    /// </summary>
    public static Color Color(string? type)
    {
        if (PackageTypes.IsMerged(type)) return MudBlazor.Color.Warning;
        if (PackageTypes.IsUnified(type)) return MudBlazor.Color.Success;
        if (string.Equals(type?.Trim(), PackageTypes.Other, StringComparison.OrdinalIgnoreCase))
            return MudBlazor.Color.Warning;
        return MudBlazor.Color.Default; // LCS
    }

    /// <summary>One-line explanation of what the type means, for a tooltip.</summary>
    public static string Hint(string? type)
    {
        if (PackageTypes.IsUnified(type))
            return "Unified package — deployable by Power Platform (PAC) as is.";
        if (PackageTypes.IsMerged(type))
            return "Merged — LCS package built by combining several packages here. Double-check before deploying.";
        if (string.Equals(type?.Trim(), PackageTypes.Lcs, StringComparison.OrdinalIgnoreCase))
            return "LCS package — must be converted to Unified before PAC can deploy it.";
        return "Unrecognized package shape — may not deploy. Review its contents.";
    }
}
