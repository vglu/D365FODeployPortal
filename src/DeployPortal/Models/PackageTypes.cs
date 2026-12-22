namespace DeployPortal.Models;

/// <summary>
/// Package types stored in <see cref="Package.PackageType"/> and the rules that depend on them.
/// Detection lives in <c>PackageAnalyzer.DetectPackageType</c>, which returns these same strings.
/// </summary>
public static class PackageTypes
{
    /// <summary>LCS deployable package (AOSService/ folder).</summary>
    public const string Lcs = "LCS";

    /// <summary>LCS package built by merging several LCS packages in the portal.</summary>
    public const string Merged = "Merged";

    /// <summary>Unified package for Power Platform (TemplatePackage.dll), deployable by PAC as is.</summary>
    public const string Unified = "Unified";

    /// <summary>Not recognized. Treated as LCS for merge and conversion.</summary>
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All = [Lcs, Merged, Unified, Other];

    public static bool IsUnified(string? type) => Is(type, Unified);

    public static bool IsMerged(string? type) => Is(type, Merged);

    /// <summary>LCS or Merged: has LCS layout.</summary>
    public static bool IsLcsLayout(string? type) => Is(type, Lcs) || Is(type, Merged);

    /// <summary>Must be converted to Unified before PAC can deploy it.</summary>
    public static bool RequiresConversion(string? type) => !IsUnified(type);

    /// <summary>
    /// Canonical stored value for a type a caller asked for, or null when the caller wants
    /// auto-detection ("Auto", empty, or a value that is not a package type).
    /// </summary>
    public static string? NormalizeRequested(string? requested) =>
        All.FirstOrDefault(t => Is(requested, t));

    private static bool Is(string? type, string expected) =>
        string.Equals(type?.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}
