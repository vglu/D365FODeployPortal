namespace DeployPortal.Services;

/// <summary>
/// Application settings (runtime, persisted to user file). Abstraction for testability (DIP).
/// </summary>
public interface ISettingsService
{
    string ConverterEngine { get; }
    string ProcessingMode { get; }
    string AzureFunctionsUrl { get; }
    string AzureBlobConnectionString { get; }
    string AzureFunctionKey { get; }
    string ModelUtilPath { get; }
    string PacCliPath { get; }
    string PackageStoragePath { get; }
    string TempWorkingDir { get; }
    string DatabasePath { get; }
    string LcsTemplatePath { get; }
    bool SimulateDeployment { get; }
    /// <summary>When true, pre-deploy validation requires Organization Friendly Name match (if set on environment).</summary>
    bool VerifyOrganizationFriendlyNameOnDeploy { get; }
    /// <summary>When true, run pac package show before deploy to detect FO host busy (ExternalOrchestration).</summary>
    bool VerifyFoHostReadyOnDeploy { get; }
    /// <summary>
    /// Wall-clock limit in minutes for a single <c>pac package deploy</c>. On expiry the pac process is
    /// killed and the deployment is judged NeedsReview (outcome unknown). 0 or negative = no timeout.
    /// Default 240.
    /// </summary>
    int DeployTimeoutMinutes { get; }
    /// <summary>
    /// When the pre-deploy FO host probe finds the Application Host busy (ExternalOrchestration etc.),
    /// keep re-probing for up to this many minutes before giving up, instead of failing on the first
    /// probe. 0 or negative = fail fast (no waiting). Default 15. Requires VerifyFoHostReadyOnDeploy.
    /// </summary>
    int FoHostReadyWaitMinutes { get; }
    string AzureDevOpsOrganization { get; }
    string AzureDevOpsProject { get; }
    string AzureDevOpsPatEncrypted { get; }
    string ReleasePipelineFeedName { get; }
    string UserSettingsFilePath { get; }

    /// <summary>Maximum number of concurrent deployments (1–20). Stored in database. Default: 2.</summary>
    int MaxConcurrentDeployments { get; }

    /// <summary>Raised after settings were persisted successfully (outside the internal lock). Handlers may run on any thread.</summary>
    event Action? SettingsChanged;

    List<SettingsService.ToolStatus> ValidateTools();
    string GetEffectivePacPath();
    string GetEffectiveModelUtilPath();
    Dictionary<string, string> GetAllSettings();
    void SaveSettings(Dictionary<string, string> settings);
    void SaveAzureDevOpsSettings(string? patEncrypted, string? organization, string? project);
    void SaveReleasePipelineFeedName(string feedName);
}
