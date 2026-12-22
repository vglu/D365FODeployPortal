using System.Threading.Channels;
using DeployPortal.Data;
using DeployPortal.Hubs;
using DeployPortal.Models;
using DeployPortal.Services.Deployment;
using DeployPortal.Services.Deployment.Isolation;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace DeployPortal.Services;

public record DeploymentRequest(int DeploymentId);

public class DeploymentOrchestrator : BackgroundService
{
    /// <summary>
    /// Minimum delay between starting one deployment and the next.
    /// Parallel long installs stay allowed (MaxConcurrentDeployments); this only staggers the
    /// unsafe PAC auth/bind window so two deploys do not create/select profiles at once.
    /// </summary>
    public const int DelayBetweenStartsSeconds = 90;
    private static readonly TimeSpan DelayBetweenStarts = TimeSpan.FromSeconds(DelayBetweenStartsSeconds);

    private readonly Channel<DeploymentRequest> _channel;
    private readonly IServiceProvider _services;
    private readonly ILogger<DeploymentOrchestrator> _logger;
    private readonly ISettingsService _settings;
    /// <summary>UTC instant when the next deployment is allowed to begin ProcessDeployment.</summary>
    private DateTime _nextAllowedStartUtc = DateTime.MinValue;
    private readonly object _startLock = new();
    /// <summary>Serializes status transitions between workers and user cancellation.</summary>
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    public DeploymentOrchestrator(
        Channel<DeploymentRequest> channel,
        IServiceProvider services,
        ILogger<DeploymentOrchestrator> logger,
        ISettingsService settings)
    {
        _channel = channel;
        _services = services;
        _logger = logger;
        _settings = settings;
    }

    public async Task EnqueueAsync(int deploymentId)
    {
        await _channel.Writer.WriteAsync(new DeploymentRequest(deploymentId));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Recover after app restart: mark Converting/Deploying as Failed (interrupted), re-queue Queued
        try
        {
            using var scope = _services.CreateScope();
            var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var db = await dbFactory.CreateDbContextAsync(stoppingToken);

            var stuck = await db.Deployments
                .Where(d => d.Status == DeploymentStatus.Merging || d.Status == DeploymentStatus.Converting || d.Status == DeploymentStatus.Deploying)
                .ToListAsync(stoppingToken);
            foreach (var d in stuck)
            {
                // Once Deploying, the environment keeps installing even if the portal stops:
                // the outcome is unknown, not failed.
                if (d.Status == DeploymentStatus.Deploying)
                {
                    d.Status = DeploymentStatus.NeedsReview;
                    d.ErrorMessage = "The portal stopped or restarted while the package was being installed. " +
                                     "Check the package status in the environment.";
                }
                else
                {
                    d.Status = DeploymentStatus.Failed;
                    d.ErrorMessage = "Deployment was interrupted (application stopped or restarted).";
                }
                d.CompletedAt = DateTime.UtcNow;
            }
            if (stuck.Count > 0)
            {
                await db.SaveChangesAsync(stoppingToken);
                _logger.LogInformation("Closed {Count} interrupted deployment(s) (Failed, or NeedsReview if installation had started).", stuck.Count);
            }

            var queuedIds = await db.Deployments
                .Where(d => d.Status == DeploymentStatus.Queued)
                .Select(d => d.Id)
                .ToListAsync(stoppingToken);
            foreach (var id in queuedIds)
                await EnqueueAsync(id);
            if (queuedIds.Count > 0)
                _logger.LogInformation("Re-queued {Count} deployment(s) that were Queued before restart.", queuedIds.Count);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Startup recovery of deployment state failed.");
        }

        var concurrency = Math.Max(SettingsService.MinMaxConcurrentDeployments, Math.Min(SettingsService.MaxMaxConcurrentDeployments, _settings.MaxConcurrentDeployments));
        _logger.LogInformation("DeploymentOrchestrator started with {Concurrency} concurrent deployment(s).", concurrency);

        async Task RunWorkerAsync()
        {
            while (await _channel.Reader.WaitToReadAsync(stoppingToken))
            {
                if (!_channel.Reader.TryRead(out var request))
                    continue;
                try
                {
                    await WaitDelayBetweenStartsAsync(stoppingToken);
                    await ProcessDeploymentAsync(request.DeploymentId, stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing deployment {DeploymentId}", request.DeploymentId);
                }
            }
        }

        var workers = Enumerable.Range(0, concurrency).Select(_ => RunWorkerAsync()).ToArray();
        try
        {
            await Task.WhenAll(workers);
        }
        catch (OperationCanceledException)
        {
            // Graceful shutdown: host is stopping, token was canceled. Exit without logging as failure.
        }
    }

    /// <summary>
    /// Reserves a start slot under lock (no race between workers), then waits until that slot.
    /// Two workers cannot both observe "elapsed enough" and start together.
    /// </summary>
    private async Task WaitDelayBetweenStartsAsync(CancellationToken ct)
    {
        TimeSpan toWait;
        lock (_startLock)
        {
            var now = DateTime.UtcNow;
            var slot = _nextAllowedStartUtc <= now ? now : _nextAllowedStartUtc;
            toWait = slot - now;
            // Reserve the next slot immediately so concurrent workers queue behind this one.
            _nextAllowedStartUtc = slot + DelayBetweenStarts;
        }

        if (toWait > TimeSpan.Zero)
        {
            _logger.LogInformation(
                "Staggering deployment start by {Seconds:F0}s (safe PAC auth/bind window).",
                toWait.TotalSeconds);
            await Task.Delay(toWait, ct);
        }
    }

    /// <summary>
    /// Cancels a deployment that has not started installing yet. Cancellation is refused once the
    /// deployment is <see cref="DeploymentStatus.Deploying"/>: the environment is installing the package
    /// and stopping the portal would not stop it.
    /// </summary>
    public async Task<CancelDeploymentResult> CancelAsync(int deploymentId, CancellationToken ct = default)
    {
        using var scope = _services.CreateScope();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();

        await _lifecycleGate.WaitAsync(ct);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var d = await db.Deployments.FindAsync([deploymentId], ct);
            if (d == null)
                return new CancelDeploymentResult(CancelDeploymentOutcome.NotFound, null);
            if (DeploymentStatusRules.IsTerminal(d.Status))
                return new CancelDeploymentResult(CancelDeploymentOutcome.AlreadyFinished, d.Status);
            if (!DeploymentStatusRules.CanCancel(d.Status))
                return new CancelDeploymentResult(CancelDeploymentOutcome.InstallInProgress, d.Status);

            d.Status = DeploymentStatus.Cancelled;
            d.CompletedAt = DateTime.UtcNow;
            d.ErrorMessage = "Cancelled by user.";
            await db.SaveChangesAsync(ct);
            _logger.LogInformation("Deployment {Id} cancelled by user.", deploymentId);
        }
        finally
        {
            _lifecycleGate.Release();
        }

        var hub = scope.ServiceProvider.GetRequiredService<IHubContext<DeployLogHub>>();
        await hub.Clients.Group(DeployLogHub.GroupName(deploymentId))
            .SendAsync("StatusChanged", DeploymentStatus.Cancelled.ToString(), cancellationToken: ct);
        return new CancelDeploymentResult(CancelDeploymentOutcome.Cancelled, DeploymentStatus.Cancelled);
    }

    private async Task ProcessDeploymentAsync(int deploymentId, CancellationToken ct)
    {
        using var scope = _services.CreateScope();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var convertService = scope.ServiceProvider.GetRequiredService<IConvertService>();
        var deployService = scope.ServiceProvider.GetRequiredService<IDeployService>();
        var directoryManager = scope.ServiceProvider.GetRequiredService<IIsolatedDirectoryManager>();
        var hubContext = scope.ServiceProvider.GetRequiredService<IHubContext<DeployLogHub>>();
        var settingsService = scope.ServiceProvider.GetRequiredService<ISettingsService>();

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // PAC output arrives on its own threads; a DbContext must not be used concurrently.
        var dbLock = new SemaphoreSlim(1, 1);

        async Task WithDbAsync(Func<Task> action)
        {
            await dbLock.WaitAsync(ct);
            try { await action(); }
            finally { dbLock.Release(); }
        }

        var deployment = await db.Deployments
            .Include(d => d.Package)
            .Include(d => d.Environment)
            .FirstOrDefaultAsync(d => d.Id == deploymentId, ct);

        if (deployment == null)
        {
            _logger.LogWarning("Deployment {Id} not found", deploymentId);
            return;
        }

        var tempDir = settingsService.TempWorkingDir;
        var logDir = Path.Combine(tempDir, "logs");
        Directory.CreateDirectory(logDir);
        var logFilePath = Path.Combine(logDir, $"deploy_{deploymentId}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.log");

        void Log(string message, string level = "Info")
        {
            var logEntry = new DeploymentLog
            {
                DeploymentId = deploymentId,
                Timestamp = DateTime.UtcNow,
                Level = level,
                Message = message
            };
            _ = WriteLogAsync(logEntry);
        }

        async Task WriteLogAsync(DeploymentLog logEntry)
        {
            try
            {
                // V2-3: persist AND push the line inside the same serialized section. Fire-and-forget
                // Log() calls (and PAC output on its own threads) would otherwise race on the hub send
                // outside the lock and reach the client out of order. Holding the lock across the send
                // serializes it with the insert, so live order matches persisted order.
                await WithDbAsync(async () =>
                {
                    db.DeploymentLogs.Add(logEntry);
                    await db.SaveChangesAsync(ct);
                    await hubContext.Clients.Group(DeployLogHub.GroupName(deploymentId))
                        .SendAsync("ReceiveLog", DeployPortal.Hubs.DeployLogHub.FormatLogTimestamp(logEntry.Timestamp), logEntry.Level, logEntry.Message, cancellationToken: ct);
                });
            }
            catch (OperationCanceledException)
            {
                // V2-3: on shutdown the lock wait / save / send is cancelled. This runs fire-and-forget
                // (_ = WriteLogAsync(...)), so a thrown OCE would fault an unobserved task. Swallow it;
                // detach the (possibly un-saved) entry so a later SaveChangesAsync can't retry it.
                try { db.Entry(logEntry).State = EntityState.Detached; } catch { /* best effort */ }
            }
            catch (Exception ex)
            {
                // E14: drop the failed insert from the long-lived context. Left as Added, every later
                // SaveChangesAsync (TryAdvance/FinishAsync) would retry this same poisoned insert and
                // throw, stranding the deployment in its current status until the app restarts.
                try { db.Entry(logEntry).State = EntityState.Detached; } catch { /* best effort */ }
                _logger.LogWarning(ex, "Could not store log line for deployment {Id}", deploymentId);
            }
        }

        // Moves the deployment to the next in-progress status, unless the user cancelled it meanwhile.
        async Task<bool> TryAdvanceAsync(DeploymentStatus next)
        {
            var advanced = false;
            await _lifecycleGate.WaitAsync(ct);
            try
            {
                await WithDbAsync(async () =>
                {
                    await db.Entry(deployment).ReloadAsync(ct);
                    // E7: the row can be archived + permanently deleted while this deployment runs.
                    // ReloadAsync detaches a row that no longer exists; don't try to advance a ghost.
                    if (db.Entry(deployment).State == EntityState.Detached)
                    {
                        _logger.LogWarning("Deployment {Id} row disappeared (deleted during run); stopping advance.", deploymentId);
                        return;
                    }
                    if (deployment.Status == DeploymentStatus.Cancelled)
                        return;
                    deployment.Status = next;
                    deployment.StartedAt ??= DateTime.UtcNow;
                    deployment.LogFilePath = logFilePath;
                    await db.SaveChangesAsync(ct);
                    advanced = true;
                });
            }
            finally
            {
                _lifecycleGate.Release();
            }

            // Push the intermediate transition (Converting/Deploying) to the detail page so its
            // status chip and the Cancel button's enabled state update live, not only at the end.
            // A hub failure must not fail the deployment — this now runs on the install path (via the
            // onInstallStarting callback), where throwing would abort an otherwise-ready install.
            if (advanced)
            {
                try
                {
                    await hubContext.Clients.Group(DeployLogHub.GroupName(deploymentId))
                        .SendAsync("StatusChanged", next.ToString(), cancellationToken: ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Could not push {Status} status for deployment {Id}", next, deploymentId);
                }
            }
            return advanced;
        }

        async Task FinishAsync(DeploymentStatus status, string? errorMessage, bool simulated = false)
        {
            // Honest cancellation: a user Cancel writes a terminal Cancelled status under the same
            // gate. If an in-flight step then throws (e.g. conversion fails because its temp dir was
            // torn down), the catch must NOT overwrite Cancelled with Failed. Reload under the gate
            // and leave a Cancelled row alone.
            await _lifecycleGate.WaitAsync(ct);
            try
            {
                await WithDbAsync(async () =>
                {
                    await db.Entry(deployment).ReloadAsync(ct);
                    // E7: tolerate a row deleted mid-run (archived + permanently deleted). A detached
                    // entry means the row is gone — saving it would recreate/fail; just stop.
                    if (db.Entry(deployment).State == EntityState.Detached)
                    {
                        _logger.LogWarning("Deployment {Id} row disappeared (deleted during run); cannot write final status {Status}.", deploymentId, status);
                        return;
                    }
                    if (deployment.Status == DeploymentStatus.Cancelled)
                        return;
                    deployment.Status = status;
                    deployment.CompletedAt = DateTime.UtcNow;
                    deployment.ErrorMessage = errorMessage is { Length: > 2000 } ? errorMessage[..2000] : errorMessage;
                    if (simulated) deployment.IsSimulated = true;
                    await db.SaveChangesAsync(ct);
                });
            }
            finally
            {
                _lifecycleGate.Release();
            }
        }

        string? deployDir = null;
        // E3/E12/V2-1: true once the pac process has actually launched (onProcessStarted). Only after
        // that does an exception mean the outcome is unknown (NeedsReview). Flipping the status to
        // Deploying happens earlier (onInstallStarting, for cancel-disable UX), but a failure between
        // that flip and the real launch — a missing pac binary or zip — installed nothing and must stay
        // Failed, so this flag tracks the launch itself, not the status change.
        var installStarted = false;
        try
        {
            if (!await TryAdvanceAsync(DeploymentStatus.Converting))
            {
                _logger.LogInformation("Deployment {Id} was cancelled, skipping.", deploymentId);
                return;
            }

            var packageType = deployment.Package.PackageType;

            if (!PackageTypes.RequiresConversion(packageType))
            {
                Log("Package is already Unified — extracting for deployment...");

                deployDir = Path.Combine(tempDir, $"deploy_{deploymentId}_{Guid.NewGuid():N}");
                Directory.CreateDirectory(deployDir);
                System.IO.Compression.ZipFile.ExtractToDirectory(
                    deployment.Package.StoredFilePath, deployDir);

                Log("Unified package extracted successfully.");
            }
            else
            {
                // Copy package to a unique temp path first so that parallel deployments of the
                // same package get separate output dirs (no file overwrite).
                var engine = settingsService.ConverterEngine;
                var useBuiltIn = engine.Equals("BuiltIn", StringComparison.OrdinalIgnoreCase);

                Log($"Starting conversion {packageType} -> Unified (engine: {(useBuiltIn ? "Built-in" : "ModelUtil")})");

                var uniqueCopyPath = Path.Combine(tempDir, $"deploy_{deploymentId}_{Guid.NewGuid():N}.zip");
                try
                {
                    File.Copy(deployment.Package.StoredFilePath, uniqueCopyPath, overwrite: false);
                    deployDir = await convertService.ConvertToUnifiedAsync(uniqueCopyPath, msg => Log(msg));
                }
                finally
                {
                    try { if (File.Exists(uniqueCopyPath)) File.Delete(uniqueCopyPath); } catch { /* ignore */ }
                }
            }

            // Isolated PAC auth directory so parallel deployments don't interfere with each other.
            var isolatedAuthDir = directoryManager.CreateIsolatedDirectory(deploymentId);

            // E12: auth bind + pre-deploy checks run inside DeployService while this deployment is
            // still Converting, so the user can still cancel during the auth/bind window. DeployService
            // calls back right before the real install; that callback flips us to Deploying (the true
            // point of no return) or aborts if the user cancelled meanwhile.
            var outcome = await deployService.DeployPackageAsync(
                deployment.Environment,
                deployDir,
                logFilePath,
                isolatedAuthDir,
                msg => Log(msg),
                onInstallStarting: async () =>
                {
                    var advanced = await TryAdvanceAsync(DeploymentStatus.Deploying);
                    if (advanced)
                    {
                        Log($"Starting deployment to {deployment.Environment.Name}");
                    }
                    else
                    {
                        Log("Deployment cancelled by user before installation started.", "Warning");
                    }
                    return advanced;
                },
                // V2-1: the true point of no return — the pac process has launched. Only now does a
                // later exception mean the environment may be mid-install (NeedsReview).
                onProcessStarted: () => installStarted = true,
                // P2: lets the FO host busy-wait (and other pre-install steps) stop on app shutdown.
                ct: ct);

            if (outcome.Status == DeploymentStatus.Cancelled)
            {
                // User cancelled during the auth/bind window; the Cancelled status is already written.
                _logger.LogInformation("Deployment {Id} cancelled before installation started.", deploymentId);
                return;
            }

            if (outcome.IsSuccess)
            {
                await FinishAsync(DeploymentStatus.Success, null, simulated: outcome.Simulated);
                Log(outcome.Simulated
                    ? "Simulated run completed — the package was NOT installed (Settings → Simulate deployment)."
                    : "Deployment completed successfully.");
            }
            else
            {
                var message = outcome.Evidence == null ? outcome.Summary : $"{outcome.Summary} {outcome.Evidence}";
                await FinishAsync(outcome.Status, message);
                Log(outcome.Status == DeploymentStatus.NeedsReview
                        ? $"Deployment NEEDS REVIEW: {message}"
                        : $"Deployment FAILED: {message}",
                    outcome.Status == DeploymentStatus.NeedsReview ? "Warning" : "Error");
                _logger.LogWarning("Deployment {Id} ended {Status}: {Message}", deploymentId, outcome.Status, message);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // E3: if the install already started, the environment keeps installing no matter what the
            // portal does — a later exception means the outcome is unknown (NeedsReview), not Failed.
            var status = installStarted ? DeploymentStatus.NeedsReview : DeploymentStatus.Failed;
            var message = installStarted
                ? $"The portal lost contact after installation started: {ex.Message}. Check the package status in the environment."
                : ex.Message;
            await FinishAsync(status, message);
            Log(installStarted ? $"Deployment NEEDS REVIEW: {message}" : $"Deployment FAILED: {ex.Message}",
                installStarted ? "Warning" : "Error");
            if (installStarted)
                _logger.LogWarning(ex, "Deployment {Id} lost contact after install started → NeedsReview", deploymentId);
            else
                _logger.LogError(ex, "Deployment {Id} failed", deploymentId);
        }
        finally
        {
            // Keep deploy folders that a person may need to inspect. Successful runs clean up.
            var keep = deployment.Status is DeploymentStatus.Failed or DeploymentStatus.NeedsReview;
            if (!string.IsNullOrEmpty(deployDir) && Directory.Exists(deployDir))
            {
                if (keep)
                    Log($"[Debug] Keeping deploy folder for inspection: {deployDir}");
                else
                    try { Directory.Delete(deployDir, true); } catch { /* ignore */ }
            }

            // E1: drain queued (fire-and-forget) log writes, then announce the final status — here in
            // finally so the early-return paths (cancelled before/at install) run it too. Before this
            // fix an early return skipped the drain, so the "Cancelled" log line could be lost when the
            // DbContext was disposed, and the final StatusChanged never reached the page.
            await dbLock.WaitAsync(CancellationToken.None);
            dbLock.Release();

            // Don't push to the hub during host shutdown (ct cancelled) — a send with a cancelled
            // token would throw out of finally and mask the real (cancellation) exception.
            if (!ct.IsCancellationRequested)
            {
                try
                {
                    await hubContext.Clients.Group(DeployLogHub.GroupName(deploymentId))
                        .SendAsync("StatusChanged", deployment.Status.ToString(), CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not push final status for deployment {Id}", deploymentId);
                }
            }
        }
    }
}

public enum CancelDeploymentOutcome
{
    Cancelled,
    NotFound,
    AlreadyFinished,
    InstallInProgress
}

public sealed record CancelDeploymentResult(CancelDeploymentOutcome Outcome, DeploymentStatus? Status)
{
    /// <summary>Text for the user explaining the result.</summary>
    public string Message => Outcome switch
    {
        CancelDeploymentOutcome.Cancelled => "Deployment cancelled.",
        CancelDeploymentOutcome.NotFound => "Deployment not found.",
        CancelDeploymentOutcome.AlreadyFinished => $"Deployment is already {Status}.",
        CancelDeploymentOutcome.InstallInProgress =>
            "The package is already being installed in the environment and cannot be cancelled from the portal.",
        _ => Outcome.ToString()
    };
}
