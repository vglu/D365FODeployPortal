namespace DeployPortal.Models;

/// <summary>
/// Stored as int: append new values at the end only.
/// </summary>
public enum DeploymentStatus
{
    Queued,
    Merging,
    Converting,
    Deploying,
    Success,
    Failed,
    Cancelled,

    /// <summary>
    /// Package Deployer finished without failure markers, but the portal has no proof of success
    /// (no completion result, or the target organization could not be confirmed). A person must check.
    /// </summary>
    NeedsReview,

    /// <summary>
    /// The portal handed the package to the Azure DevOps Release Pipeline and the release was created.
    /// The actual install outcome lives in Azure DevOps — the portal cannot observe it, so this is NOT
    /// the same as Success.
    /// </summary>
    HandedOff
}

/// <summary>
/// Rules about the deployment lifecycle that UI, API and the orchestrator share.
/// </summary>
public static class DeploymentStatusRules
{
    /// <summary>The deployment has ended; its status will not change again.</summary>
    public static bool IsTerminal(DeploymentStatus status) => status is
        DeploymentStatus.Success or DeploymentStatus.Failed or
        DeploymentStatus.Cancelled or DeploymentStatus.NeedsReview or
        DeploymentStatus.HandedOff;

    /// <summary>Queued or in progress.</summary>
    public static bool IsActive(DeploymentStatus status) => !IsTerminal(status);

    /// <summary>
    /// Cancellation is possible only before installation starts. Once <see cref="DeploymentStatus.Deploying"/>,
    /// the package is being installed by the environment itself and stopping the portal would not stop it.
    /// </summary>
    public static bool CanCancel(DeploymentStatus status) => status is
        DeploymentStatus.Queued or DeploymentStatus.Merging or DeploymentStatus.Converting;
}
