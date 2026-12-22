using DeployPortal.Services.Deployment.Isolation;
using DeployPortal.Services.Deployment.PacCli;
using DeployPortal.Services.Deployment.Validation;

namespace DeployPortal.Services.Deployment;

/// <summary>
/// Deploys one Unified package to one environment: binds PAC, runs pre-deploy checks,
/// runs <c>pac package deploy</c> and returns the verdict from <see cref="DeploymentOutcomeJudge"/>.
/// </summary>
public class DeployService : IDeployService
{
    private readonly IPacAuthService _authService;
    private readonly IPacDeploymentService _deploymentService;
    private readonly IIsolatedDirectoryManager _directoryManager;
    private readonly IEnumerable<IDeploymentValidator> _validators;
    private readonly ISettingsService _settings;
    private readonly ILogger<DeployService> _logger;

    public DeployService(
        IPacAuthService authService,
        IPacDeploymentService deploymentService,
        IIsolatedDirectoryManager directoryManager,
        IEnumerable<IDeploymentValidator> validators,
        ISettingsService settings,
        ILogger<DeployService> logger)
    {
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _deploymentService = deploymentService ?? throw new ArgumentNullException(nameof(deploymentService));
        _directoryManager = directoryManager ?? throw new ArgumentNullException(nameof(directoryManager));
        _validators = validators ?? throw new ArgumentNullException(nameof(validators));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<DeploymentOutcome> DeployPackageAsync(
        Models.Environment environment,
        string unifiedPackageDir,
        string logFilePath,
        string isolatedAuthDir,
        Action<string>? onLog = null,
        Func<Task<bool>>? onInstallStarting = null,
        Action? onProcessStarted = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(unifiedPackageDir);
        ArgumentNullException.ThrowIfNull(logFilePath);
        ArgumentNullException.ThrowIfNull(isolatedAuthDir);

        onLog?.Invoke($"[Isolation] Using dedicated PAC auth directory: {isolatedAuthDir}");
        _logger.LogInformation("Starting deployment to {Env} using isolated auth dir: {Dir}", environment.Name, isolatedAuthDir);

        string? deployZipPath = null;
        try
        {
            var packagePath = Path.Combine(unifiedPackageDir, "TemplatePackage.dll");
            if (!File.Exists(packagePath))
                throw new FileNotFoundException($"TemplatePackage.dll not found in {unifiedPackageDir}", packagePath);

            var importConfigPath = Path.Combine(unifiedPackageDir, "PackageAssets", "ImportConfig.xml");
            if (!File.Exists(importConfigPath))
            {
                throw new FileNotFoundException(
                    "ImportConfig.xml not found next to TemplatePackage.dll. " +
                    $"Looked for: {importConfigPath}",
                    importConfigPath);
            }

            // Exclusive bind window: auth + who + pre-deploy probes must not overlap another
            // deployment's auth. Released before the long install so installs run in parallel.
            using (var session = await _authService.BindAsync(environment, isolatedAuthDir, onLog))
            {
                // One zip for FO host probe + package deploy (DLL + PackageAssets stay together).
                onLog?.Invoke("Packaging Unified folder for PAC (probe + deploy)...");
                deployZipPath = UnifiedPackageZipBuilder.CreateZip(unifiedPackageDir);
                onLog?.Invoke($"Unified zip: {Path.GetFileName(deployZipPath)}");

                var context = new DeploymentContext
                {
                    Environment = environment,
                    IsolatedAuthDir = isolatedAuthDir,
                    LogFilePath = logFilePath,
                    PackagePath = packagePath,
                    DeployZipPath = deployZipPath,
                    PacAuthWhoOutput = session.WhoOutput,
                    VerifyOrganizationFriendlyName = _settings.VerifyOrganizationFriendlyNameOnDeploy,
                    VerifyFoHostReadyOnDeploy = _settings.VerifyFoHostReadyOnDeploy,
                    FoHostReadyWaitMinutes = _settings.FoHostReadyWaitMinutes
                };

                foreach (var validator in _validators)
                {
                    _logger.LogDebug("Running pre-deploy validator: {ValidatorType}", validator.GetType().Name);
                    await validator.ValidateAsync(context, onLog, ct);
                }

                if (_settings.SimulateDeployment)
                {
                    onLog?.Invoke("[SIMULATION] Deployment is disabled in Settings. Package deploy skipped. Auth and connection check completed successfully.");
                    onLog?.Invoke($"Deployment to {environment.Name} completed (simulated).");
                    _logger.LogInformation("Deployment simulated (SimulateDeployment = true)");
                    return DeploymentOutcome.AsSimulated("Simulated: package deploy skipped (Settings → Simulate deployment).");
                }

                // Re-select right before deploy so package deploy cannot pick up another profile.
                await session.ReleaseForDeployAsync();
                onLog?.Invoke($"Starting deployment to {environment.Name}...");
            }

            // E12: the real point of no return. Everything above (auth bind, pre-deploy checks) ran
            // while the deployment was still cancellable. Let the caller flip it to Deploying now —
            // and abort cleanly if the user cancelled during the bind window.
            if (onInstallStarting != null && !await onInstallStarting())
            {
                onLog?.Invoke("Deployment cancelled before installation started.");
                return new DeploymentOutcome(
                    Models.DeploymentStatus.Cancelled,
                    "Cancelled by user before installation started.");
            }

            var deployTimeoutMinutes = _settings.DeployTimeoutMinutes;
            TimeSpan? deployTimeout = deployTimeoutMinutes > 0 ? TimeSpan.FromMinutes(deployTimeoutMinutes) : null;

            var pacResult = await _deploymentService.DeployAsync(packagePath, logFilePath, isolatedAuthDir, onLog, deployZipPath, onProcessStarted, deployTimeout);
            onLog?.Invoke($"PAC package deploy finished for {environment.Name} (exit code {pacResult.ExitCode}).");

            // A timed-out (killed) install is an unknown outcome, never a plain Failed: the package may
            // still be installing on the environment. Short-circuit to NeedsReview before the Judge,
            // which would otherwise read the kill's -1 exit code as Failed.
            if (pacResult.TimedOut)
            {
                var timeoutMsg =
                    $"pac package deploy exceeded the {deployTimeoutMinutes}-minute timeout and was terminated. " +
                    "The install may still be in progress on the environment — check the package status there " +
                    "before retrying. (Adjust the limit in Settings → Deploy timeout.)";
                onLog?.Invoke($"[Outcome] NeedsReview: {timeoutMsg}");
                _logger.LogWarning(
                    "Deployment to {Env} timed out after {Minutes} min; judged NeedsReview.",
                    environment.Name, deployTimeoutMinutes);
                return new DeploymentOutcome(
                    Models.DeploymentStatus.NeedsReview,
                    timeoutMsg,
                    LastLine(pacResult.StandardOutput));
            }

            var logFileText = await ReadLogFileAsync(logFilePath);
            if (logFileText == null)
                onLog?.Invoke($"[Outcome] Package Deployer log file not found: {logFilePath}. Judging from PAC output only.");

            var outcome = DeploymentOutcomeJudge.Judge(
                pacResult.ExitCode,
                $"{pacResult.StandardOutput}\n{pacResult.StandardError}",
                logFileText,
                environment.Url);

            onLog?.Invoke($"[Outcome] {outcome.Status}: {outcome.Summary}");
            _logger.LogInformation(
                "Deployment to {Env} judged {Status}: {Summary} Evidence: {Evidence}",
                environment.Name, outcome.Status, outcome.Summary, outcome.Evidence);
            return outcome;
        }
        finally
        {
            if (!string.IsNullOrEmpty(deployZipPath))
            {
                try
                {
                    if (File.Exists(deployZipPath))
                        File.Delete(deployZipPath);
                }
                catch
                {
                    /* ignore */
                }
            }

            onLog?.Invoke("[Cleanup] Removing isolated PAC auth directory...");
            _directoryManager.DeleteIsolatedDirectory(isolatedAuthDir);
            onLog?.Invoke($"[Cleanup] Removed isolated PAC auth directory: {isolatedAuthDir}");
        }
    }

    /// <summary>Last non-empty, trimmed line of the given text (used as outcome evidence). Null if none.</summary>
    private static string? LastLine(string? text) =>
        text?.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .LastOrDefault(l => l.Length > 0);

    /// <summary>Reads the Package Deployer log, tolerating a writer that has not let go yet. Null if absent.</summary>
    private async Task<string?> ReadLogFileAsync(string logFilePath)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                if (!File.Exists(logFilePath))
                    return null;
                await using var stream = new FileStream(logFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return await reader.ReadToEndAsync();
            }
            catch (IOException ex) when (attempt < 3)
            {
                _logger.LogDebug(ex, "Log file busy, retrying: {Path}", logFilePath);
                await Task.Delay(1000);
            }
            catch (Exception ex)
            {
                // E11: any read failure (IOException after retries, UnauthorizedAccessException, etc.)
                // must return null, not throw. A throw here would reach the orchestrator and be judged
                // Failed; returning null lets the Judge treat "no readable log" as NeedsReview.
                _logger.LogWarning(ex, "Could not read Package Deployer log: {Path}", logFilePath);
                return null;
            }
        }

        return null;
    }
}
