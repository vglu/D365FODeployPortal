using System.Globalization;

namespace DeployPortal.Components;

/// <summary>
/// One place for how byte sizes are shown across every page. Previously each page (Packages,
/// PackageDetails, Deploy) and PackageService carried its own identical copy of this formatter;
/// they drifted in precision and units. This is the single source of truth.
/// Binary units (1 KB = 1024 B) to match what the file system and Windows report.
/// </summary>
public static class SizeDisplay
{
    /// <summary>e.g. "812 B", "4.2 KB", "128.0 MB", "1.75 GB".</summary>
    public static string Format(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return string.Format(CultureInfo.InvariantCulture, "{0:F1} KB", bytes / 1024.0);
        if (bytes < 1024L * 1024 * 1024) return string.Format(CultureInfo.InvariantCulture, "{0:F1} MB", bytes / 1024.0 / 1024.0);
        return string.Format(CultureInfo.InvariantCulture, "{0:F2} GB", bytes / 1024.0 / 1024.0 / 1024.0);
    }
}
