using DeployPortal.Services.Deployment.PacCli;

namespace DeployPortal.Services.Deployment.Validation;

/// <summary>
/// Pre-deploy probe: runs <c>pac package show</c> against the Unified zip so Package Deployer
/// reads FO Application Host state before a long <c>pac package deploy</c>.
/// Fails early on ExternalOrchestration / EnvironmentNotInReadyState / host mismatch.
/// </summary>
public class PreDeployFoHostValidator : IDeploymentValidator
{
    private readonly IPacCliExecutor _pacExecutor;
    private readonly ILogger<PreDeployFoHostValidator> _logger;

    public PreDeployFoHostValidator(
        IPacCliExecutor pacExecutor,
        ILogger<PreDeployFoHostValidator> logger)
    {
        _pacExecutor = pacExecutor ?? throw new ArgumentNullException(nameof(pacExecutor));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }


    /// <summary>
    /// How long to sleep between busy-host re-probes. 60 s in production; tests set it smaller.
    /// </summary>
    internal TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Test-only: overrides the wait budget (normally derived from <see cref="DeploymentContext.FoHostReadyWaitMinutes"/>
    /// in whole minutes) so the busy-wait loop can be exercised with sub-second budgets.
    /// </summary>
    internal TimeSpan? WaitBudgetOverride { get; set; }

    public async Task ValidateAsync(DeploymentContext context, Action<string>? onLog = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.VerifyFoHostReadyOnDeploy)
        {
            onLog?.Invoke("[Pre-Deploy FO Host] Skipped (probe disabled in Settings).");
            return;
        }

        if (string.IsNullOrWhiteSpace(context.DeployZipPath) || !File.Exists(context.DeployZipPath))
        {
            throw new InvalidOperationException(
                "Cannot probe FO Application Host: Unified deploy zip is missing. " +
                "Ensure DeployZipPath is set before PreDeployFoHostValidator runs.");
        }

        var packageDir = Path.GetDirectoryName(context.PackagePath)
            ?? throw new InvalidOperationException($"Cannot resolve directory for package: {context.PackagePath}");

        // P2: when the host is busy, keep re-probing up to this budget instead of failing on the first
        // probe. A brief ExternalOrchestration/servicing window then clears on its own and the deploy
        // proceeds, rather than forcing the user to notice and retry by hand.
        var waitMinutes = context.FoHostReadyWaitMinutes;
        var budget = WaitBudgetOverride ?? (waitMinutes > 0 ? TimeSpan.FromMinutes(waitMinutes) : (TimeSpan?)null);
        var deadline = budget.HasValue ? DateTime.UtcNow + budget.Value : (DateTime?)null;
        var attempt = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            attempt++;

            onLog?.Invoke(attempt == 1
                ? "[Pre-Deploy FO Host] Probing Application Host via pac package show (before full deploy)..."
                : $"[Pre-Deploy FO Host] Re-probing Application Host (attempt {attempt})...");
            _logger.LogInformation(
                "FO host probe (attempt {Attempt}): package show on {Zip} for env {Env}",
                attempt, context.DeployZipPath, context.Environment.Name);

            var envVars = new Dictionary<string, string>
            {
                ["PAC_AUTH_PROFILE_DIRECTORY"] = context.IsolatedAuthDir
            };

            // E18: ArgumentList form — the zip path comes from the configurable TempWorkingDir.
            var arguments = new List<string> { "package", "show", "--package", context.DeployZipPath, "--verbose" };
            var result = await _pacExecutor.ExecuteAsync(
                arguments,
                packageDir,
                envVars,
                onOutput: line => onLog?.Invoke($"[FO Host Probe] {line}"),
                onError: line => onLog?.Invoke($"[FO Host Probe][ERROR] {line}"));

            var combined = $"{result.StandardOutput}\n{result.StandardError}";
            var busy = PackageDeployFailureDetector.FindFoHostBusyEvidence(combined);

            if (busy == null)
            {
                // Host-busy markers are the main goal. Non-zero exit without those markers is logged but
                // does not block deploy (package show can fail for unrelated reasons on some PAC versions).
                if (!result.IsSuccess)
                {
                    onLog?.Invoke(
                        $"[Pre-Deploy FO Host] Warning: pac package show exited {result.ExitCode} " +
                        "without FO host-busy markers; continuing to deploy.");
                    _logger.LogWarning(
                        "FO host probe exited {Code} without busy markers for {Env}",
                        result.ExitCode, context.Environment.Name);
                    return;
                }

                onLog?.Invoke(attempt == 1
                    ? "[Pre-Deploy FO Host] Probe OK — no ExternalOrchestration / host-busy markers."
                    : $"[Pre-Deploy FO Host] Host became ready after {attempt} probe(s); continuing to deploy.");
                _logger.LogInformation("FO host probe passed for {Env} on attempt {Attempt}", context.Environment.Name, attempt);
                return;
            }

            // Host is busy. Give up if waiting is disabled or the budget is exhausted.
            if (deadline == null || DateTime.UtcNow >= deadline.Value)
            {
                _logger.LogWarning("FO host probe failed (busy/not ready) after {Attempt} attempt(s): {Evidence}", attempt, busy);
                var waited = waitMinutes > 0
                    ? $"The host was still busy after waiting up to {waitMinutes} min.\n\n"
                    : "";
                throw new InvalidOperationException(
                    "PRE-DEPLOY FO HOST CHECK FAILED: the Finance and Operations Application Host " +
                    "will not accept packages right now.\n\n" +
                    waited +
                    $"{busy}\n\n" +
                    "Typical causes: another package install, servicing, copy/sync, or ExternalOrchestration. " +
                    "Wait until the host is ready, then retry. Full package deploy was not started.");
            }

            // Still within budget: wait and re-probe. Clamp the sleep so we never overshoot the deadline.
            var remaining = deadline.Value - DateTime.UtcNow;
            var delay = remaining < PollInterval ? remaining : PollInterval;
            if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
            onLog?.Invoke(
                $"[Pre-Deploy FO Host] Host busy ({busy}). Waiting {delay.TotalSeconds:0}s before re-probing " +
                $"(budget {waitMinutes} min).");
            await Task.Delay(delay, ct);
        }
    }
}
