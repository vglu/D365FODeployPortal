namespace DeployPortal.Services.Deployment.PacCli;

/// <summary>
/// Default implementation of IPacDeploymentService.
/// Handles PAC CLI package deployment.
/// </summary>
public class PacDeploymentService : IPacDeploymentService
{
    private readonly IPacCliExecutor _pacExecutor;
    private readonly ILogger<PacDeploymentService> _logger;

    public PacDeploymentService(
        IPacCliExecutor pacExecutor,
        ILogger<PacDeploymentService> logger)
    {
        _pacExecutor = pacExecutor ?? throw new ArgumentNullException(nameof(pacExecutor));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<PacCliResult> DeployAsync(
        string packagePath,
        string logFilePath,
        string isolatedAuthDir,
        Action<string>? onLog = null,
        string? prebuiltZipPath = null,
        Action? onProcessStarted = null,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(packagePath);
        ArgumentNullException.ThrowIfNull(logFilePath);
        ArgumentNullException.ThrowIfNull(isolatedAuthDir);

        if (!File.Exists(packagePath))
        {
            throw new FileNotFoundException($"Package not found: {packagePath}", packagePath);
        }

        var packageDir = Path.GetDirectoryName(packagePath)
            ?? throw new InvalidOperationException($"Cannot resolve directory for package: {packagePath}");

        var assetsDir = Path.Combine(packageDir, "PackageAssets");
        var importConfigPath = Path.Combine(assetsDir, "ImportConfig.xml");
        if (!File.Exists(importConfigPath))
        {
            throw new FileNotFoundException(
                "ImportConfig.xml not found next to TemplatePackage.dll. " +
                "Expected PackageAssets/ImportConfig.xml in the Unified package output. " +
                $"Looked for: {importConfigPath}",
                importConfigPath);
        }

        var assetCount = Directory.Exists(assetsDir)
            ? Directory.GetFiles(assetsDir).Length
            : 0;
        onLog?.Invoke($"Package: {packagePath}");
        onLog?.Invoke($"PackageAssets: {assetCount} file(s), ImportConfig present.");

        var ownsZip = string.IsNullOrWhiteSpace(prebuiltZipPath);
        string deployZipPath;
        if (!ownsZip)
        {
            deployZipPath = prebuiltZipPath!;
            if (!File.Exists(deployZipPath))
                throw new FileNotFoundException($"Prebuilt Unified zip not found: {deployZipPath}", deployZipPath);
            onLog?.Invoke($"Using prebuilt Unified zip for PAC: {Path.GetFileName(deployZipPath)}");
        }
        else
        {
            deployZipPath = UnifiedPackageZipBuilder.CreateZip(packageDir);
            onLog?.Invoke($"Packaging Unified folder for PAC: {Path.GetFileName(deployZipPath)}");
        }

        try
        {
            _logger.LogInformation(
                "Deploying package zip: {Zip} (from {Dir})",
                deployZipPath,
                packageDir);

            var envVars = new Dictionary<string, string>
            {
                ["PAC_AUTH_PROFILE_DIRECTORY"] = isolatedAuthDir
            };

            // E18: ArgumentList form — deployZipPath/logFilePath come from the configurable
            // TempWorkingDir, so pass them as discrete tokens instead of interpolating into a string.
            var arguments = new List<string>
            {
                "package", "deploy", "--logConsole", "--verbose",
                "--package", deployZipPath,
                "--logFile", logFilePath
            };

            if (timeout.HasValue && timeout.Value > TimeSpan.Zero)
                onLog?.Invoke($"Deploy timeout: the install will be terminated if it runs longer than {timeout.Value.TotalMinutes:0} min.");

            var result = await _pacExecutor.ExecuteAsync(
                arguments,
                packageDir,
                envVars,
                onOutput: onLog,
                onError: line => onLog?.Invoke($"[ERROR] {line}"),
                onProcessStarted: onProcessStarted,
                timeout: timeout);

            // No verdict here: exit code 0 is not proof of success (ADR-001).
            // DeploymentOutcomeJudge decides from this output and the log file.
            _logger.LogInformation("PAC package deploy exited with code {Code} (timedOut={TimedOut})", result.ExitCode, result.TimedOut);
            return result;
        }
        finally
        {
            if (ownsZip)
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
        }
    }
}
