using DeployPortal.Models;

namespace DeployPortal.Models.Api;

/// <summary>Deployment summary for API responses.</summary>
public class DeploymentDto
{
    public int Id { get; set; }
    public int PackageId { get; set; }
    public int EnvironmentId { get; set; }
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// E9: true when <see cref="Status"/> is a final state and will not change — Success, Failed,
    /// Cancelled, NeedsReview or HandedOff. Poll until this is true; clients must not treat only
    /// Success/Failed/Cancelled as terminal, or they will poll NeedsReview/HandedOff forever.
    /// </summary>
    public bool IsTerminal { get; set; }

    /// <summary>E2: true when this was a simulated run — the package was not actually installed.</summary>
    public bool IsSimulated { get; set; }
    public DateTime QueuedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? ErrorMessage { get; set; }
    public string? DevOpsTaskUrl { get; set; }

    public static DeploymentDto From(Deployment d)
    {
        return new DeploymentDto
        {
            Id = d.Id,
            PackageId = d.PackageId,
            EnvironmentId = d.EnvironmentId,
            Status = d.Status.ToString(),
            IsTerminal = DeploymentStatusRules.IsTerminal(d.Status),
            IsSimulated = d.IsSimulated,
            QueuedAt = d.QueuedAt,
            StartedAt = d.StartedAt,
            CompletedAt = d.CompletedAt,
            ErrorMessage = d.ErrorMessage,
            DevOpsTaskUrl = d.DevOpsTaskUrl
        };
    }
}
