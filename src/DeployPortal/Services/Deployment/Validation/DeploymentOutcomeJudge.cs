using DeployPortal.Models;

namespace DeployPortal.Services.Deployment.Validation;

/// <summary>
/// Final verdict on a package deployment, with the line that proves it.
/// </summary>
public sealed record DeploymentOutcome(DeploymentStatus Status, string Summary, string? Evidence = null, bool Simulated = false)
{
    public static DeploymentOutcome Succeeded(string summary, string? evidence = null) =>
        new(DeploymentStatus.Success, summary, evidence);

    /// <summary>E2: a simulated run — nothing was installed. Status stays Success so the history row
    /// isn't an alarming failure, but <see cref="Simulated"/> drives a distinct "Simulated" chip.</summary>
    public static DeploymentOutcome AsSimulated(string summary) =>
        new(DeploymentStatus.Success, summary, Evidence: null, Simulated: true);

    public bool IsSuccess => Status == DeploymentStatus.Success;
}

/// <summary>
/// Decides how a <c>pac package deploy</c> run ended. Single place for the rule
/// "PAC exit code 0 is not success: trust Package Deployer's own output" (ADR-001).
/// Pure: give it the process result and the log file text, get a verdict back.
/// </summary>
/// <remarks>
/// Order of rules:
/// 1. Non-zero exit code → Failed.
/// 2. Install-failure markers (or generic errors without a SUCCESS result) → Failed.
/// 3. Package Deployer targeted a different organization → Failed.
/// 4. Neither a SUCCESS result nor a target organization → Failed (Package Deployer never reached the org).
/// 5. SUCCESS result missing, or target organization missing → NeedsReview (no proof either way).
/// 6. Otherwise → Success.
/// </remarks>
public static class DeploymentOutcomeJudge
{
    internal const string OrganizationUriMarker = "Deployment Target Organization Uri:";

    public static DeploymentOutcome Judge(
        int exitCode,
        string? processOutput,
        string? logFileText,
        string expectedEnvironmentUrl)
    {
        var text = $"{processOutput}\n{logFileText}";

        if (exitCode != 0)
        {
            return new DeploymentOutcome(
                DeploymentStatus.Failed,
                $"PAC package deploy failed with exit code {exitCode}.",
                PackageDeployFailureDetector.FindFailureEvidence(text) ?? LastNonEmptyLine(processOutput));
        }

        var failure = PackageDeployFailureDetector.FindFailureEvidence(text);
        if (failure != null)
        {
            return new DeploymentOutcome(
                DeploymentStatus.Failed,
                "Package Deployer reported an install failure (PAC exit code was 0).",
                failure);
        }

        var targetUri = FindTargetOrganizationUri(text);
        // E4: compare by host, not substring. A substring match let "org.crm.dynamics.com"
        // pass for a target of "myorg.crm.dynamics.com" (wrong org judged as right).
        var expected = (expectedEnvironmentUrl ?? "").Trim().TrimEnd('/');
        var expectedHost = HostOf(expected);
        var targetHost = HostOf(targetUri);
        if (targetUri != null && expected.Length > 0)
        {
            // Fail safe: if either side can't be reduced to a host, we cannot confirm the target is
            // right, so don't silently pass — send it for review instead of risking a wrong-org Success.
            if (expectedHost == null || targetHost == null)
            {
                return new DeploymentOutcome(
                    DeploymentStatus.NeedsReview,
                    "Could not confirm the target organization against the configured environment URL " +
                    "(one of them is not a valid host). Check the package status in the environment.",
                    targetUri);
            }
            if (!string.Equals(targetHost, expectedHost, StringComparison.OrdinalIgnoreCase))
            {
                return new DeploymentOutcome(
                    DeploymentStatus.Failed,
                    $"Package was deployed to the WRONG environment. Expected {expected}, Package Deployer targeted {targetUri}.",
                    targetUri);
            }
        }

        var completedWithSuccess = PackageDeployFailureDetector.HasSuccessResult(text);

        if (!completedWithSuccess && targetUri == null)
        {
            // E11: distinguish "the log says nothing happened" from "we could not read the log".
            // With the Package Deployer log in hand, no org + no result is real evidence of failure
            // (e.g. missing ImportConfig). With no log to read, we have no proof either way.
            if (logFileText == null)
            {
                return new DeploymentOutcome(
                    DeploymentStatus.NeedsReview,
                    "PAC finished (exit code 0) but no Package Deployer log was available to confirm the " +
                    "result, and its output shows neither a result nor a target organization. " +
                    "Check the package status in the environment.",
                    LastNonEmptyLine(processOutput));
            }

            return new DeploymentOutcome(
                DeploymentStatus.Failed,
                "Package Deployer did not reach the target organization and reported no result " +
                "(for example missing ImportConfig).",
                LastNonEmptyLine(processOutput));
        }

        if (!completedWithSuccess)
        {
            return new DeploymentOutcome(
                DeploymentStatus.NeedsReview,
                "Package Deployer reported no completion result. Check the package status in the environment.",
                LastNonEmptyLine(processOutput));
        }

        if (targetUri == null)
        {
            return new DeploymentOutcome(
                DeploymentStatus.NeedsReview,
                "Package Deployer reported success, but the target organization could not be confirmed from its output.",
                PackageDeployFailureDetector.FindSuccessLine(text));
        }

        return DeploymentOutcome.Succeeded(
            $"Package Deployer reported success on {targetUri}.",
            PackageDeployFailureDetector.FindSuccessLine(text));
    }

    private static string? FindTargetOrganizationUri(string text)
    {
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = line.IndexOf(OrganizationUriMarker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) continue;
            var uri = line[(idx + OrganizationUriMarker.Length)..].Trim();
            if (uri.Length > 0) return uri;
        }

        return null;
    }

    /// <summary>Host of a bare host ("env.crm.dynamics.com") or a full URL. Null if it can't be parsed.</summary>
    private static string? HostOf(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var s = value.Trim();
        if (!s.Contains("://")) s = "https://" + s;
        return Uri.TryCreate(s, UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Host) ? u.Host : null;
    }

    private static string? LastNonEmptyLine(string? text) =>
        text?.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .LastOrDefault(l => l.Length > 0);
}
