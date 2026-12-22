using System.Diagnostics;

namespace DeployPortal.Services.Deployment.PacCli;

/// <summary>
/// Default implementation of IPacCliExecutor using System.Diagnostics.Process.
/// Executes PAC CLI commands with custom environment variables.
/// </summary>
public class PacCliExecutor : IPacCliExecutor
{
    private readonly string _pacCliPath;
    private readonly ILogger<PacCliExecutor> _logger;

    public PacCliExecutor(string pacCliPath, ILogger<PacCliExecutor> logger)
    {
        _pacCliPath = pacCliPath ?? throw new ArgumentNullException(nameof(pacCliPath));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<PacCliResult> ExecuteAsync(
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IDictionary<string, string>? environmentVariables = null,
        Action<string>? onOutput = null,
        Action<string>? onError = null,
        Action? onProcessStarted = null,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(workingDirectory);

        var psi = new ProcessStartInfo
        {
            FileName = _pacCliPath,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        // Each token passed verbatim — the OS cannot reinterpret spaces/quotes in a value as
        // extra arguments. This is the injection-safe path for any non-constant argument.
        foreach (var arg in arguments)
            psi.ArgumentList.Add(arg);

        return RunAsync(psi, RedactForLog(arguments), environmentVariables, onOutput, onError, onProcessStarted, timeout);
    }

    /// <summary>Joins argument tokens for logging, masking the value after a secret-bearing flag.</summary>
    private static string RedactForLog(IReadOnlyList<string> arguments)
    {
        var parts = new List<string>(arguments.Count);
        var maskNext = false;
        foreach (var arg in arguments)
        {
            if (maskNext)
            {
                parts.Add("***");
                maskNext = false;
                continue;
            }
            parts.Add(arg);
            maskNext = arg.Equals("--clientSecret", StringComparison.OrdinalIgnoreCase)
                       || arg.Equals("--secret", StringComparison.OrdinalIgnoreCase);
        }
        return string.Join(' ', parts);
    }

    private async Task<PacCliResult> RunAsync(
        ProcessStartInfo psi,
        string argumentsForLog,
        IDictionary<string, string>? environmentVariables,
        Action<string>? onOutput,
        Action<string>? onError,
        Action? onProcessStarted,
        TimeSpan? timeout)
    {
        // Apply custom environment variables (e.g., PAC_AUTH_PROFILE_DIRECTORY)
        if (environmentVariables != null)
        {
            foreach (var (key, value) in environmentVariables)
            {
                psi.EnvironmentVariables[key] = value;
                _logger.LogDebug("Set environment variable: {Key}={Value}", key, value);
            }
        }

        using var process = new Process { StartInfo = psi };

        var outputBuilder = new System.Text.StringBuilder();
        var errorBuilder = new System.Text.StringBuilder();

        process.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                outputBuilder.AppendLine(e.Data);
                onOutput?.Invoke(e.Data);
                _logger.LogDebug("[PAC] {Line}", e.Data);
            }
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                errorBuilder.AppendLine(e.Data);
                onError?.Invoke(e.Data);
                _logger.LogWarning("[PAC Error] {Line}", e.Data);
            }
        };

        _logger.LogInformation("Executing PAC CLI: {Path} {Args}", _pacCliPath, argumentsForLog);
        
        process.Start();
        // The process has actually launched: Process.Start did not throw. Signal the caller so it can
        // treat a later failure as "outcome unknown" rather than "never started". A throw above (e.g.
        // a bad pac path → Win32Exception) skips this, so the caller correctly sees it as not started.
        onProcessStarted?.Invoke();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var timedOut = false;
        if (timeout.HasValue && timeout.Value > TimeSpan.Zero)
        {
            using var timeoutCts = new CancellationTokenSource(timeout.Value);
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                timedOut = true;
                var minutes = timeout.Value.TotalMinutes;
                onError?.Invoke($"[TIMEOUT] pac did not finish within {minutes:0} min; terminating the process.");
                _logger.LogError(
                    "PAC CLI exceeded the {Minutes:0}-minute timeout; killing the process tree. Args: {Args}",
                    minutes, argumentsForLog);
                try
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                }
                catch (Exception killEx)
                {
                    _logger.LogWarning(killEx, "Failed to kill the timed-out PAC process.");
                }

                // Reap the (now killed) process so its exit is observed and the output readers flush.
                try { await process.WaitForExitAsync(); } catch { /* already gone */ }
            }
        }
        else
        {
            await process.WaitForExitAsync();
        }

        var result = new PacCliResult
        {
            // A killed process has no meaningful exit code; use -1 and the TimedOut flag so callers
            // judge it as "outcome unknown" rather than a real non-zero failure.
            ExitCode = timedOut ? -1 : process.ExitCode,
            StandardOutput = outputBuilder.ToString(),
            StandardError = errorBuilder.ToString(),
            TimedOut = timedOut
        };

        if (timedOut)
        {
            _logger.LogError("PAC CLI timed out and was terminated.");
        }
        else if (result.ExitCode != 0)
        {
            _logger.LogError(
                "PAC CLI failed with exit code {ExitCode}. Error: {Error}",
                result.ExitCode,
                result.StandardError);
        }
        else
        {
            _logger.LogInformation("PAC CLI completed successfully");
        }

        return result;
    }
}
