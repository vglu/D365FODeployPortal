using DeployPortal.Models;
using MudBlazor;

namespace DeployPortal.Components;

/// <summary>
/// How each <see cref="EnvironmentType"/> looks in the UI. One place for every page.
/// Prod is Error-coloured so a production target is unmistakable in any picker.
/// </summary>
public static class EnvironmentTypeDisplay
{
    public static MudBlazor.Color Color(EnvironmentType type) => type switch
    {
        EnvironmentType.Prod => MudBlazor.Color.Error,
        EnvironmentType.Uat => MudBlazor.Color.Warning,
        EnvironmentType.Dev => MudBlazor.Color.Info,
        _ => MudBlazor.Color.Default
    };

    public static string Label(EnvironmentType type) => type switch
    {
        EnvironmentType.Uat => "UAT",
        EnvironmentType.Unknown => "Not set",
        _ => type.ToString()
    };

    public static string Icon(EnvironmentType type) => type switch
    {
        EnvironmentType.Prod => Icons.Material.Filled.Warning,
        EnvironmentType.Uat => Icons.Material.Filled.Science,
        EnvironmentType.Dev => Icons.Material.Filled.Code,
        _ => Icons.Material.Filled.HelpOutline
    };

    /// <summary>Production targets get the strongest deploy confirmation (type-the-name).</summary>
    public static bool IsHighRisk(EnvironmentType type) => type == EnvironmentType.Prod;
}
