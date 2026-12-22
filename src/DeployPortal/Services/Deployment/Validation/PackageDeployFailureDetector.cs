namespace DeployPortal.Services.Deployment.Validation;

/// <summary>
/// Detects Package Deployer / PAC CLI failure signals that may appear even when PAC exits with code 0.
/// </summary>
public static class PackageDeployFailureDetector
{
    // Explicit install-failure markers observed in PAC / PackageDeployer output.
    // Any of these fails the deployment, even if PAC later prints Result:SUCCESS.
    private static readonly string[] HardFailureMarkers =
    [
        "RaiseFailEvent",
        "Installation failed for Finance and Operations",
        "Error: Installation failed",
        "PROCESS COMPLETED. Result:FAILED",
        "Failed to Load the Import Configuration",
        "Config File Missing",
        "Selected Plugin is null",
        "Package deployment failed",
        "The installation of the package failed",
        "Failed to parse package",
        "ExternalOrchestration",
        "Mismatched to Finance and Operations Application Host",
        "Finance and Operations module validation failure",
        "Configuration Read Failed",
        "EnvironmentNotInReadyState",
        "Environment has unexpected state",
        "Request cannot be accepted on the host environment"
    ];

    // Generic error markers. Package Deployer also logs these for errors it recovers from
    // (e.g. a dropped connection while updating the packageHistoryRecord bookkeeping row),
    // so they count as failure only when PAC did not report Result:SUCCESS.
    private static readonly string[] SoftFailureMarkers =
    [
        "PackageDeployVerb Error"
    ];

    // Errors about Package Deployer's own history/status bookkeeping record. Not an install failure.
    private static readonly string[] NonFatalContextMarkers =
    [
        "packageHistoryRecord",
        "PackageHistory entity record"
    ];

    private const string SuccessCompletionMarker = "PROCESS COMPLETED. Result:SUCCESS";

    /// <summary>
    /// Markers that mean the FO Application Host will not accept packages right now.
    /// Used by the pre-deploy <c>pac package show</c> probe (narrower than full deploy failure scan).
    /// </summary>
    private static readonly string[] FoHostBusyMarkers =
    [
        "ExternalOrchestration",
        "EnvironmentNotInReadyState",
        "Mismatched to Finance and Operations Application Host",
        "Request cannot be accepted on the host environment",
        "Environment has unexpected state",
        "FinOps environment state is:"
    ];

    /// <summary>
    /// Returns the first line that indicates deployment failure, or null if none found.
    /// Hard markers always count. Generic error lines count only when PAC did not report
    /// <c>Result:SUCCESS</c>, and never when they concern the packageHistoryRecord bookkeeping.
    /// </summary>
    public static string? FindFailureEvidence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .ToList();

        foreach (var line in lines)
        {
            if (ContainsAny(line, HardFailureMarkers))
                return line;
        }

        if (HasSuccessResult(text))
            return null;

        foreach (var line in lines)
        {
            if (ContainsAny(line, NonFatalContextMarkers))
                continue;

            // PAC CLI summary lines: "Error: <message>"
            if (line.StartsWith("Error:", StringComparison.OrdinalIgnoreCase) && line.Length > "Error:".Length)
                return line;

            if (ContainsAny(line, SoftFailureMarkers))
                return line;
        }

        return null;
    }

    /// <summary>
    /// Returns evidence that the FO host is busy / not ready for package apply, or null.
    /// </summary>
    public static string? FindFoHostBusyEvidence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (ContainsAny(trimmed, FoHostBusyMarkers))
                return trimmed;
        }

        return null;
    }

    public static bool HasFailure(string? text) => FindFailureEvidence(text) != null;

    /// <summary>Package Deployer printed its final <c>Result:SUCCESS</c> line.</summary>
    public static bool HasSuccessResult(string? text) => FindSuccessLine(text) != null;

    public static string? FindSuccessLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        return text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.Contains(SuccessCompletionMarker, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsAny(string line, string[] markers)
    {
        foreach (var marker in markers)
        {
            if (line.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
