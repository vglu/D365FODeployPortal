using Microsoft.AspNetCore.SignalR;

namespace DeployPortal.Hubs;

/// <summary>
/// Server push for deployment progress.
/// Server -> client messages (sent through IHubContext by DeploymentOrchestrator):
///   ReceiveLog(string timestampIso8601Utc, string level, string message)
///   StatusChanged(string status)
/// Both go to the group <see cref="GroupName(int)"/>. Group membership is per connection id, so a client
/// MUST call <see cref="JoinDeploymentGroup"/> again after every reconnect.
/// </summary>
public class DeployLogHub : Hub
{
    public static string GroupName(int deploymentId) => $"deployment-{deploymentId}";

    /// <summary>
    /// The one wire format for log timestamps: ISO-8601 in UTC (e.g. 2026-12-18T09:15:03.1234567Z).
    /// The orchestrator must send this instead of "HH:mm:ss" (see report).
    /// </summary>
    public static string FormatLogTimestamp(DateTime timestamp)
    {
        var utc = timestamp.Kind == DateTimeKind.Local
            ? timestamp.ToUniversalTime()
            : DateTime.SpecifyKind(timestamp, DateTimeKind.Utc);
        return utc.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task JoinDeploymentGroup(int deploymentId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(deploymentId));
    }

    public async Task LeaveDeploymentGroup(int deploymentId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(deploymentId));
    }
}
