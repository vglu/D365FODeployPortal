using System.Text.RegularExpressions;

namespace DeployPortal.Services.Deployment.PacCli;

/// <summary>
/// Default implementation of IPacAuthService.
/// Handles PAC CLI authentication using Service Principal or interactive device code flow.
/// </summary>
public class PacAuthService : IPacAuthService
{
    /// <summary>
    /// Only one deployment at a time may run PAC auth create/select/who/pre-bind.
    /// Long package installs release this gate and run in parallel.
    /// </summary>
    private static readonly SemaphoreSlim AuthBindGate = new(1, 1);

    private readonly IPacCliExecutor _pacExecutor;
    private readonly ISecretProtectionService _secretService;
    private readonly ISettingsService _settings;
    private readonly ILogger<PacAuthService> _logger;

    public PacAuthService(
        IPacCliExecutor pacExecutor,
        ISecretProtectionService secretService,
        ISettingsService settings,
        ILogger<PacAuthService> logger)
    {
        _pacExecutor = pacExecutor ?? throw new ArgumentNullException(nameof(pacExecutor));
        _secretService = secretService ?? throw new ArgumentNullException(nameof(secretService));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<PacAuthSession> BindAsync(
        Models.Environment environment,
        string isolatedAuthDir,
        Action<string>? onLog = null,
        bool useAuthBindGate = true)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(isolatedAuthDir);

        Directory.CreateDirectory(isolatedAuthDir);
        var envVars = new Dictionary<string, string>
        {
            ["PAC_AUTH_PROFILE_DIRECTORY"] = isolatedAuthDir
        };
        var profileName = GetSafeProfileName(environment.Name);

        // V2-4: a UI "Test connection" runs with useAuthBindGate = false so a hung probe cannot hold the
        // shared window and stall queued deployments. It is safe because this bind uses its own isolated
        // PAC_AUTH_PROFILE_DIRECTORY and a unique profile name.
        if (useAuthBindGate)
        {
            onLog?.Invoke("[Auth bind] Waiting for exclusive PAC auth/bind window...");
            await AuthBindGate.WaitAsync();
            onLog?.Invoke("[Auth bind] Exclusive PAC auth/bind window acquired.");
        }
        var gate = new AuthBindGateReleaser(useAuthBindGate, onLog);
        try
        {
            if (environment.HasServicePrincipal)
                await AuthenticateWithServicePrincipalAsync(environment, envVars, onLog);
            else
                await AuthenticateInteractivelyAsync(environment, envVars, onLog);

            await SelectAuthProfileAsync(profileName, envVars, onLog);

            onLog?.Invoke("Verifying connection (pac auth who)...");
            var whoOutput = await WhoAmIAsync(envVars);
            onLog?.Invoke("Connection verified.");

            return new PacAuthSession(
                whoOutput,
                () => SelectAuthProfileAsync(profileName, envVars, onLog),
                gate);
        }
        catch
        {
            gate.Dispose();
            throw;
        }
    }

    private sealed class AuthBindGateReleaser(bool acquired, Action<string>? onLog) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            // Nothing to release when the gate was never taken (Test connection path).
            if (!acquired) return;
            AuthBindGate.Release();
            onLog?.Invoke("[Auth bind] Exclusive PAC auth/bind window released (long deploy may run in parallel).");
        }
    }

    private async Task<string> WhoAmIAsync(Dictionary<string, string> envVars)
    {
        var workingDir = GetWorkingDirectory();
        var result = await _pacExecutor.ExecuteAsync(new List<string> { "auth", "who" }, workingDir, envVars);

        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(
                $"'pac auth who' failed with exit code {result.ExitCode}. " +
                $"Error: {result.StandardError}");
        }

        return result.StandardOutput;
    }

    private async Task AuthenticateWithServicePrincipalAsync(
        Models.Environment environment,
        Dictionary<string, string> envVars,
        Action<string>? onLog)
    {
        _logger.LogInformation(
            "Authenticating to {Url} using Service Principal {AppId}",
            environment.Url,
            environment.ApplicationId);
        
        onLog?.Invoke($"Authenticating to {environment.Url} (Service Principal)...");

        var clientSecret = _secretService.Decrypt(environment.ClientSecretEncrypted);
        // Normalize URL: no trailing slash to avoid "//.default" in token scope (PAC appends /.default)
        var environmentUrl = (environment.Url ?? "").TrimEnd('/');
        // --name: isolated profile per environment so parallel deployments do not conflict (each run uses PAC_AUTH_PROFILE_DIRECTORY + named profile)
        var profileName = GetSafeProfileName(environment.Name);
        // E13 (SECURITY): pass each token via ArgumentList. environment.Url/TenantId/ApplicationId
        // and the client secret are user-entered; building a single command string let a value
        // containing spaces or quotes inject extra PAC arguments.
        var arguments = new List<string>
        {
            "auth", "create",
            "--name", profileName,
            "--applicationId", environment.ApplicationId ?? "",
            "--clientSecret", clientSecret ?? "",
            "--tenant", environment.TenantId ?? "",
            "--environment", environmentUrl,
            "--accept-cleartext-caching"
        };

        var workingDir = GetWorkingDirectory();
        var result = await _pacExecutor.ExecuteAsync(
            arguments,
            workingDir,
            envVars,
            onOutput: onLog,
            onError: line => onLog?.Invoke($"[ERROR] {line}"));

        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(
                $"PAC authentication (Service Principal) failed with exit code {result.ExitCode}. " +
                $"Error: {result.StandardError}");
        }

        // PAC can exit 0 but still report connection failure in output (e.g. "The user is not a member of the organization")
        var combinedOutput = (result.StandardOutput + "\n" + result.StandardError);
        if (combinedOutput.Contains("Could not connect to the Dataverse organization", StringComparison.OrdinalIgnoreCase) ||
            combinedOutput.Contains("The user is not a member of the organization", StringComparison.OrdinalIgnoreCase) ||
            combinedOutput.Contains("invalid status code 'Forbidden'", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "PAC authentication reported connection failure. The Service Principal may not have access to this environment. " +
                "Check that the app is a member of the target organization. PAC output: " + combinedOutput.Trim());
        }

        _logger.LogInformation("Service Principal authentication successful");
    }

    private async Task AuthenticateInteractivelyAsync(
        Models.Environment environment,
        Dictionary<string, string> envVars,
        Action<string>? onLog)
    {
        _logger.LogInformation("Authenticating to {Url} using interactive device code flow", environment.Url);
        
        onLog?.Invoke($"Authenticating to {environment.Url} (interactive — open the link from the log and enter the code)...");

        var environmentUrl = (environment.Url ?? "").TrimEnd('/');
        var profileName = GetSafeProfileName(environment.Name);
        // E13 (SECURITY): ArgumentList form — environmentUrl is user-entered.
        var arguments = new List<string>
        {
            "auth", "create",
            "--name", profileName,
            "--environment", environmentUrl,
            "--deviceCode",
            "--accept-cleartext-caching"
        };
        var workingDir = GetWorkingDirectory();
        
        var result = await _pacExecutor.ExecuteAsync(
            arguments,
            workingDir,
            envVars,
            onOutput: onLog,
            onError: line => onLog?.Invoke($"[ERROR] {line}"));

        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(
                $"PAC authentication (interactive) failed with exit code {result.ExitCode}. " +
                $"Error: {result.StandardError}");
        }

        var combinedOutputInteractive = (result.StandardOutput + "\n" + result.StandardError);
        if (combinedOutputInteractive.Contains("Could not connect to the Dataverse organization", StringComparison.OrdinalIgnoreCase) ||
            combinedOutputInteractive.Contains("The user is not a member of the organization", StringComparison.OrdinalIgnoreCase) ||
            combinedOutputInteractive.Contains("invalid status code 'Forbidden'", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "PAC authentication reported connection failure. You may not have access to this environment. PAC output: " + combinedOutputInteractive.Trim());
        }

        _logger.LogInformation("Interactive authentication successful");
    }

    private async Task SelectAuthProfileAsync(
        string profileName,
        Dictionary<string, string> envVars,
        Action<string>? onLog)
    {
        onLog?.Invoke($"Selecting PAC auth profile: {profileName}");
        var workingDir = GetWorkingDirectory();
        var result = await _pacExecutor.ExecuteAsync(
            new List<string> { "auth", "select", "--name", profileName },
            workingDir,
            envVars,
            onOutput: onLog,
            onError: line => onLog?.Invoke($"[ERROR] {line}"));

        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(
                $"PAC 'auth select --name {profileName}' failed with exit code {result.ExitCode}. " +
                $"Error: {result.StandardError}");
        }

        _logger.LogInformation("PAC auth profile selected: {Profile}", profileName);
    }

    private string GetWorkingDirectory()
    {
        var path = _settings.GetEffectiveModelUtilPath();
        return !string.IsNullOrEmpty(path) 
            ? Path.GetDirectoryName(path)! 
            : AppContext.BaseDirectory;
    }

    /// <summary>Safe profile name for pac auth create --name (alphanumeric, dash, underscore; max 50 chars).</summary>
    private static string GetSafeProfileName(string? environmentName)
    {
        var raw = environmentName ?? "Env";
        var sanitized = Regex.Replace(raw, @"[^a-zA-Z0-9\-_]", "_");
        if (sanitized.Length > 50) sanitized = sanitized[..50];
        return "Deploy_" + (string.IsNullOrEmpty(sanitized) ? "Env" : sanitized);
    }
}
