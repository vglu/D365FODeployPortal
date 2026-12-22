using DeployPortal.Models;
using MudBlazor;

namespace DeployPortal.Components;

/// <summary>
/// How each <see cref="DeploymentStatus"/> looks in the UI. One place for every page.
/// </summary>
public static class DeploymentStatusDisplay
{
    public static MudBlazor.Color Color(DeploymentStatus status) => status switch
    {
        DeploymentStatus.Success => MudBlazor.Color.Success,
        DeploymentStatus.Failed => MudBlazor.Color.Error,
        // Cancelled is a neutral outcome (user stopped it before install), so it is NOT Warning.
        // Warning is reserved for NeedsReview — the one terminal state that needs a human to act.
        DeploymentStatus.Cancelled => MudBlazor.Color.Default,
        DeploymentStatus.NeedsReview => MudBlazor.Color.Warning,
        // Handed off to Azure DevOps — the portal cannot see the outcome, so it is Info, not Success-green.
        DeploymentStatus.HandedOff => MudBlazor.Color.Info,
        DeploymentStatus.Deploying or DeploymentStatus.Converting or DeploymentStatus.Merging => MudBlazor.Color.Info,
        _ => MudBlazor.Color.Default
    };

    /// <summary>Human-readable label. Enum names are single words except these.</summary>
    public static string Label(DeploymentStatus status) => status switch
    {
        DeploymentStatus.NeedsReview => "Needs review",
        DeploymentStatus.HandedOff => "Handed off",
        _ => status.ToString()
    };

    public static string Icon(DeploymentStatus status) => status switch
    {
        DeploymentStatus.Success => Icons.Material.Filled.CheckCircle,
        DeploymentStatus.Failed => Icons.Material.Filled.Error,
        DeploymentStatus.Cancelled => Icons.Material.Filled.Cancel,
        DeploymentStatus.NeedsReview => Icons.Material.Filled.ReportProblem,
        DeploymentStatus.Deploying => Icons.Material.Filled.RocketLaunch,
        DeploymentStatus.Converting => Icons.Material.Filled.Transform,
        DeploymentStatus.Merging => Icons.Material.Filled.MergeType,
        DeploymentStatus.Queued => Icons.Material.Filled.Schedule,
        DeploymentStatus.HandedOff => Icons.Material.Filled.CallMade,
        _ => Icons.Material.Filled.HelpOutline
    };

    public static string Hint(DeploymentStatus status) => status switch
    {
        DeploymentStatus.Success => "Package Deployer reported success on the expected environment",
        DeploymentStatus.Failed => "Stopped due to error — check the log",
        DeploymentStatus.Cancelled => "Cancelled by user before installation",
        DeploymentStatus.NeedsReview => "No proof of success or failure — check the package status in the environment",
        DeploymentStatus.Deploying => "Environment is installing the package (cannot be cancelled)",
        DeploymentStatus.Converting => "LCS → Unified conversion",
        DeploymentStatus.Merging => "Combining LCS sources",
        DeploymentStatus.Queued => "Waiting for an available worker",
        DeploymentStatus.HandedOff => "Release created in Azure DevOps — the install outcome is tracked there, not in the portal",
        _ => ""
    };
}
